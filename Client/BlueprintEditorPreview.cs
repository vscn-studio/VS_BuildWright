using System.Numerics;
using System.Runtime.InteropServices;
using Buildwright.Core;
using Newtonsoft.Json.Linq;
using OpenTK.Graphics.OpenGL4;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace Buildwright.Client;

internal readonly record struct BlueprintSurface(BlueprintCell Cell, int BlockId, BlueprintCell Normal, Vector3 Point);

/// <summary>The depth test writes both the visible atlas color and the owning block/face.
/// Reading the second attachment also picks cutouts, sloped faces and meshes spanning several cells.</summary>
internal sealed class BlueprintEditorPreview : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Vertex(Vector3 Position, Vector2 UV, uint Color, uint Block);
    private readonly record struct Batch(int Texture, int Start, int Count);
    private static readonly BlueprintCell[] Normals = [new(-1, 0, 0), new(1, 0, 0), new(0, -1, 0), new(0, 1, 0), new(0, 0, -1), new(0, 0, 1)];
    private readonly List<(BlueprintCell Position, int Id)> blocks = [];
    private readonly List<Batch> batches = [];
    private int program, vao, vertexBuffer, indexBuffer, framebuffer, texture, picking, depth;
    private int width, height, revision = -1;
    private float yaw, pitch, zoom;
    private Vector2 pan, size, scale;
    private Vector3 center, right, up;
    private float radius;
    private bool dirty = true;
    private (int X, int Y) lastPixel = (-1, -1);
    private BlueprintSurface? lastHit;
    public int Texture => texture;
    public bool Empty => blocks.Count == 0;
    public System.Func<BlueprintCell, bool>? Visible { get; set; }
    public void InvalidateGeometry() => revision = -1;

    public BlueprintEditorPreview() => ResetView();
    public void ResetView()
    {
        yaw = .72f; pitch = .48f; zoom = 1; pan = default; dirty = true;
    }
    public void Orbit(Vector2 delta)
    {
        yaw -= delta.X * .009f;
        pitch = Math.Clamp(pitch + delta.Y * .009f, -1.54f, 1.54f);
        dirty = true;
    }
    public void Pan(Vector2 delta) { pan += delta; dirty = true; }
    public void Zoom(float wheel) { zoom = Math.Clamp(zoom * MathF.Pow(1.18f, wheel), .12f, 48f); dirty = true; }

    public void Render(ICoreClientAPI api, BlueprintBlockEditSession session, Vector2 viewSize)
    {
        // Keep screen/picking coordinates in ImGui units even on a scaled framebuffer.
        viewSize = Vector2.Max(Vector2.One, viewSize);
        var density = ImGuiNET.ImGui.GetIO().DisplayFramebufferScale;
        int w = Math.Clamp((int)MathF.Round(viewSize.X * density.X), 1, 4096);
        int h = Math.Clamp((int)MathF.Round(viewSize.Y * density.Y), 1, 4096);
        if (revision == session.Revision && size == viewSize && width == w && height == h && !dirty) return;
        using var state = new PreviewGlState();
        EnsureProgram();
        if (revision != session.Revision)
        {
            var doc = session.BuildDocument(false);
            var schematic = MeshSchematic(doc);
            Upload(visit => BuildwrightGhostMesh.VisitEditorCells(api, schematic, doc, visit), session.Dimensions);
            revision = session.Revision;
        }
        GL.ActiveTexture(TextureUnit.Texture0);
        size = viewSize;
        if (width != w || height != h) Resize(w, h);
        Draw();
        lastPixel = (-1, -1);
        dirty = false;
    }

    // The viewport and geometry export need only these native fields. Opaque entity streams and
    // third-party mod data can fail a schematic import while its renderable cells are still intact.
    internal static BlockSchematic MeshSchematic(BlueprintDocument doc)
    {
        var data = doc.Schematic;
        var size = BlueprintEditor.Dimensions(doc);
        static Dictionary<int, AssetLocation> Palette(JToken? token) =>
            ((JObject?)token ?? []).Properties().Where(p => p.Value.Type == JTokenType.String)
                .ToDictionary(p => int.Parse(p.Name), p => new AssetLocation(p.Value.Value<string>()!));
        return new BlockSchematic
        {
            SizeX = size.X,
            SizeY = size.Y,
            SizeZ = size.Z,
            BlockCodes = Palette(data["BlockCodes"]),
            ItemCodes = Palette(data["ItemCodes"]),
            Indices = data["Indices"]?.ToObject<List<uint>>() ?? [],
            BlockIds = data["BlockIds"]?.ToObject<List<int>>() ?? [],
            DecorIndices = data["DecorIndices"]?.ToObject<List<uint>>() ?? [],
            DecorIds = data["DecorIds"]?.ToObject<List<long>>() ?? [],
            BlockEntities = data["BlockEntities"]?.ToObject<Dictionary<uint, string>>() ?? []
        };
    }

    private unsafe void Upload(Action<Action<uint, int, MeshData?>> visit, BlueprintCell dimensions)
    {
        var vertices = new List<Vertex>();
        var indices = new Dictionary<int, List<int>>();
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        blocks.Clear();
        var fallback = CubeMeshUtil.GetCube(.5f, .5f, new Vintagestory.API.MathTools.Vec3f(.5f, .5f, .5f));
        visit((packed, id, mesh) =>
        {
            var cell = BlueprintCell.From(BlueprintEditor.Unpack(packed));
            if (Visible != null && !Visible(cell)) return;
            var offset = new Vector3(cell.X, cell.Y, cell.Z);
            bool placeholder = mesh == null;
            mesh ??= fallback;
            uint block = (uint)blocks.Count;
            blocks.Add((cell, id));
            int start = vertices.Count;
            for (int i = 0; i < mesh.VerticesCount; i++)
            {
                var p = offset + new Vector3(mesh.xyz[i * 3], mesh.xyz[i * 3 + 1], mesh.xyz[i * 3 + 2]);
                var uv = mesh.Uv == null ? default : new Vector2(mesh.Uv[i * 2], mesh.Uv[i * 2 + 1]);
                uint color = placeholder ? 0xffbb59dd : mesh.Rgba == null ? uint.MaxValue : BitConverter.ToUInt32(mesh.Rgba, i * 4);
                vertices.Add(new(p, uv, color, block));
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
            for (int i = 0; i < mesh.IndicesCount; i += mesh.IndicesPerFace)
            {
                int face = i / mesh.IndicesPerFace;
                int atlas = 0;
                if (!placeholder && mesh.TextureIds is { Length: > 0 })
                    atlas = face < mesh.TextureIndicesCount ? mesh.TextureIds[mesh.TextureIndices[face]] : mesh.TextureIds[0];
                if (!indices.TryGetValue(atlas, out var list)) indices[atlas] = list = [];
                int end = Math.Min(i + mesh.IndicesPerFace, mesh.IndicesCount);
                for (int k = i; k < end; k++) list.Add(start + mesh.Indices[k]);
            }
        });
        if (vertices.Count == 0)
        {
            min = new(dimensions.X / 2, 0, dimensions.Z / 2);
            max = min + Vector3.One;
        }
        center = (min + max) * .5f;
        radius = Math.Max(.6f, (max - min).Length() * .5f);
        GL.BindVertexArray(vao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, vertexBuffer);
        fixed (Vertex* data = CollectionsMarshal.AsSpan(vertices))
            GL.BufferData(BufferTarget.ArrayBuffer, vertices.Count * (nint)sizeof(Vertex), (nint)data, BufferUsageHint.StaticDraw);
        GL.BindBuffer(BufferTarget.ElementArrayBuffer, indexBuffer);
        int count = indices.Values.Sum(v => v.Count);
        GL.BufferData(BufferTarget.ElementArrayBuffer, count * (nint)sizeof(int), IntPtr.Zero, BufferUsageHint.StaticDraw);
        batches.Clear();
        int first = 0;
        foreach (var (atlas, list) in indices)
        {
            fixed (int* data = CollectionsMarshal.AsSpan(list))
                GL.BufferSubData(BufferTarget.ElementArrayBuffer, first * (nint)sizeof(int), list.Count * (nint)sizeof(int), (nint)data);
            batches.Add(new(atlas, first, list.Count));
            first += list.Count;
        }
    }

    private void Draw()
    {
        GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, framebuffer);
        GL.Viewport(0, 0, width, height);
        GL.Disable(EnableCap.ScissorTest);
        GL.Disable(EnableCap.Blend);
        GL.Disable(EnableCap.CullFace);
        GL.Enable(EnableCap.DepthTest);
        GL.DepthFunc(DepthFunction.Less);
        GL.DepthMask(true);
        GL.ColorMask(true, true, true, true);
        GL.ClearBuffer(ClearBuffer.Color, 0, new float[4]);
        GL.ClearBuffer(ClearBuffer.Color, 1, new uint[4]);
        float far = 1;
        GL.ClearBuffer(ClearBuffer.Depth, 0, ref far);
        float cs = MathF.Cos(yaw), sn = MathF.Sin(yaw);
        right = new(cs, 0, -sn);
        up = new(-sn * MathF.Sin(pitch), MathF.Cos(pitch), -cs * MathF.Sin(pitch));
        float pixels = Math.Min(size.X, size.Y) * .43f * zoom / radius;
        scale = new(pixels * 2 / size.X, pixels * 2 / size.Y);
        GL.UseProgram(program);
        void Vec3(string name, Vector3 v) => GL.Uniform3(GL.GetUniformLocation(program, name), v.X, v.Y, v.Z);
        Vec3("center", center); Vec3("right", right); Vec3("up", up);
        GL.Uniform1(GL.GetUniformLocation(program, "depthRange"), radius + 2);
        GL.Uniform2(GL.GetUniformLocation(program, "scale"), scale.X, scale.Y);
        GL.Uniform2(GL.GetUniformLocation(program, "pan"), pan.X * 2 / size.X, -pan.Y * 2 / size.Y);
        GL.Uniform1(GL.GetUniformLocation(program, "atlas"), 0);
        GL.BindSampler(0, 0);
        GL.BindVertexArray(vao);
        foreach (var batch in batches)
        {
            GL.BindTexture(TextureTarget.Texture2D, batch.Texture);
            GL.Uniform1(GL.GetUniformLocation(program, "textured"), batch.Texture == 0 ? 0 : 1);
            GL.DrawElements(PrimitiveType.Triangles, batch.Count, DrawElementsType.UnsignedInt, batch.Start * (nint)sizeof(int));
        }
    }

    public Vector2 Project(Vector3 p)
    {
        p -= center;
        return size * .5f + pan + new Vector2(Vector3.Dot(p, right), -Vector3.Dot(p, up)) * scale * size * .5f;
    }

    private Vector3 OnViewPlane(Vector2 screen)
    {
        var pixel = (screen - size * .5f - pan) * 2 / (scale * size);
        return center + right * pixel.X - up * pixel.Y;
    }

    public BlueprintCell DragDelta(Vector2 start, Vector2 end, BlueprintCell face)
    {
        var direction = Vector3.Cross(right, up);
        var normal = new Vector3(face.X, face.Y, face.Z);
        var delta = OnViewPlane(end) - OnViewPlane(start);
        float denominator = Vector3.Dot(direction, normal);
        if (MathF.Abs(denominator) < .02f) return default;
        delta -= direction * (Vector3.Dot(delta, normal) / denominator);
        return new((int)MathF.Round(delta.X), (int)MathF.Round(delta.Y), (int)MathF.Round(delta.Z));
    }

    public void CenterOn(BlueprintCell p)
    {
        pan += size * .5f - Project(new Vector3(p.X + .5f, p.Y + .5f, p.Z + .5f));
        dirty = true;
    }

    public BlueprintSurface? Pick(Vector2 point)
    {
        if (framebuffer == 0 || point.X < 0 || point.Y < 0 || point.X >= size.X || point.Y >= size.Y) return null;
        int x = (int)(point.X * width / size.X);
        int y = height - 1 - (int)(point.Y * height / size.Y);
        if (lastPixel == (x, y)) return lastHit;
        int previous = GL.GetInteger(GetPName.ReadFramebufferBinding);
        int pack = GL.GetInteger(GetPName.PixelPackBufferBinding);
        int skipX = GL.GetInteger(GetPName.PackSkipPixels), skipY = GL.GetInteger(GetPName.PackSkipRows);
        int swap = GL.GetInteger(GetPName.PackSwapBytes);
        uint value = 0;
        float z = 1;
        try
        {
            GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, framebuffer);
            GL.ReadBuffer(ReadBufferMode.ColorAttachment1);
            GL.BindBuffer(BufferTarget.PixelPackBuffer, 0);
            GL.PixelStore(PixelStoreParameter.PackSkipPixels, 0);
            GL.PixelStore(PixelStoreParameter.PackSkipRows, 0);
            GL.PixelStore(PixelStoreParameter.PackSwapBytes, 0);
            GL.ReadPixels(x, y, 1, 1, PixelFormat.RedInteger, PixelType.UnsignedInt, ref value);
            if (value != 0) GL.ReadPixels(x, y, 1, 1, PixelFormat.DepthComponent, PixelType.Float, ref z);
        }
        finally
        {
            GL.BindBuffer(BufferTarget.PixelPackBuffer, pack);
            GL.PixelStore(PixelStoreParameter.PackSkipPixels, skipX);
            GL.PixelStore(PixelStoreParameter.PackSkipRows, skipY);
            GL.PixelStore(PixelStoreParameter.PackSwapBytes, swap);
            GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, previous);
        }
        lastPixel = (x, y);
        if (value == 0) return lastHit = null;
        uint key = value - 1;
        var block = blocks[(int)(key / 6)];
        var pixel = new Vector2((x + .5f) * size.X / width, (height - y - .5f) * size.Y / height);
        var position = OnViewPlane(pixel) + Vector3.Cross(right, up) * ((1 - 2 * z) * (radius + 2));
        return lastHit = new(block.Position, block.Id, Normals[key % 6], position);
    }

    public HashSet<BlueprintCell> PickRectangle(Vector2 start, Vector2 end)
    {
        var result = new HashSet<BlueprintCell>();
        if (framebuffer == 0) return result;
        var lo = Vector2.Clamp(Vector2.Min(start, end) / size, Vector2.Zero, Vector2.One);
        var hi = Vector2.Clamp(Vector2.Max(start, end) / size, Vector2.Zero, Vector2.One);
        int x = (int)(lo.X * width), y = (int)((1 - hi.Y) * height);
        int w = Math.Min(width - x, (int)MathF.Ceiling(hi.X * width) - x), h = Math.Min(height - y, (int)MathF.Ceiling((1 - lo.Y) * height) - y);
        if (w <= 0 || h <= 0) return result;
        int previous = GL.GetInteger(GetPName.ReadFramebufferBinding), pack = GL.GetInteger(GetPName.PixelPackBufferBinding);
        int row = GL.GetInteger(GetPName.PackRowLength), skipX = GL.GetInteger(GetPName.PackSkipPixels), skipY = GL.GetInteger(GetPName.PackSkipRows);
        int alignment = GL.GetInteger(GetPName.PackAlignment), swap = GL.GetInteger(GetPName.PackSwapBytes);
        try
        {
            GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, framebuffer);
            GL.ReadBuffer(ReadBufferMode.ColorAttachment1);
            GL.BindBuffer(BufferTarget.PixelPackBuffer, 0);
            GL.PixelStore(PixelStoreParameter.PackAlignment, 4);
            GL.PixelStore(PixelStoreParameter.PackRowLength, 0);
            GL.PixelStore(PixelStoreParameter.PackSkipPixels, 0);
            GL.PixelStore(PixelStoreParameter.PackSkipRows, 0);
            GL.PixelStore(PixelStoreParameter.PackSwapBytes, 0);
            // Read strips so a full-screen marquee does not allocate a second framebuffer.
            var values = new uint[w * Math.Min(h, 64)];
            for (int offset = 0; offset < h; offset += 64)
            {
                int rows = Math.Min(64, h - offset);
                GL.ReadPixels(x, y + offset, w, rows, PixelFormat.RedInteger, PixelType.UnsignedInt, values);
                for (int i = 0; i < w * rows; i++)
                    if (values[i] != 0) result.Add(blocks[(int)((values[i] - 1) / 6)].Position);
            }
        }
        finally
        {
            GL.PixelStore(PixelStoreParameter.PackAlignment, alignment);
            GL.PixelStore(PixelStoreParameter.PackRowLength, row);
            GL.PixelStore(PixelStoreParameter.PackSkipPixels, skipX);
            GL.PixelStore(PixelStoreParameter.PackSkipRows, skipY);
            GL.PixelStore(PixelStoreParameter.PackSwapBytes, swap);
            GL.BindBuffer(BufferTarget.PixelPackBuffer, pack);
            GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, previous);
        }
        return result;
    }

    private void Resize(int w, int h)
    {
        if (framebuffer == 0)
        {
            framebuffer = GL.GenFramebuffer(); texture = GL.GenTexture();
            picking = GL.GenRenderbuffer(); depth = GL.GenRenderbuffer();
        }
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffer);
        GL.BindBuffer(BufferTarget.PixelUnpackBuffer, 0);
        GL.BindTexture(TextureTarget.Texture2D, texture);
        GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8, w, h, 0, PixelFormat.Rgba, PixelType.UnsignedByte, IntPtr.Zero);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
        GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, texture, 0);
        void Attach(int buffer, RenderbufferStorage format, FramebufferAttachment attachment)
        {
            GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, buffer);
            GL.RenderbufferStorage(RenderbufferTarget.Renderbuffer, format, w, h);
            GL.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, attachment, RenderbufferTarget.Renderbuffer, buffer);
        }
        Attach(picking, RenderbufferStorage.R32ui, FramebufferAttachment.ColorAttachment1);
        Attach(depth, RenderbufferStorage.DepthComponent24, FramebufferAttachment.DepthAttachment);
        GL.DrawBuffers(2, new[] { DrawBuffersEnum.ColorAttachment0, DrawBuffersEnum.ColorAttachment1 });
        var status = GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
        if (status != FramebufferErrorCode.FramebufferComplete) throw new InvalidOperationException(status.ToString());
        width = w; height = h;
    }

    private unsafe void EnsureProgram()
    {
        if (program != 0) return;
        const string vertexSource = """
            #version 330 core
            layout(location=0) in vec3 position;
            layout(location=1) in vec2 uv;
            layout(location=2) in vec4 color;
            layout(location=3) in uint block;
            uniform vec3 center, right, up;
            uniform vec2 scale, pan;
            uniform float depthRange;
            out vec3 pos;
            out vec2 texcoord;
            out vec4 tint;
            flat out uint owner;
            void main() {
                vec3 d = position - center;
                gl_Position = vec4(vec2(dot(d,right), dot(d,up))*scale + pan, -dot(d,cross(right,up))/depthRange, 1);
                pos = position; texcoord = uv; tint = color; owner = block;
            }
            """;
        const string fragmentSource = """
            #version 330 core
            in vec3 pos; in vec2 texcoord; in vec4 tint; flat in uint owner;
            uniform sampler2D atlas; uniform int textured;
            layout(location=0) out vec4 color; layout(location=1) out uint hit;
            void main() {
                vec4 c = tint;
                if (textured != 0) c *= texture(atlas, texcoord);
                if (c.a < .05) discard;
                vec3 n = normalize(cross(dFdx(pos), dFdy(pos)));
                vec3 a = abs(n);
                uint face = a.x >= a.y && a.x >= a.z ? (n.x > 0 ? 1u : 0u)
                          : a.y >= a.z ? (n.y > 0 ? 3u : 2u) : (n.z > 0 ? 5u : 4u);
                color = vec4(c.rgb * (.72 + .28 * dot(n, normalize(vec3(.4,.9,.6)))), c.a);
                hit = 1u + owner * 6u + face;
            }
            """;
        int vs = 0, fs = 0;
        try
        {
            vs = Compile(ShaderType.VertexShader, vertexSource);
            fs = Compile(ShaderType.FragmentShader, fragmentSource);
            program = GL.CreateProgram(); GL.AttachShader(program, vs); GL.AttachShader(program, fs); GL.LinkProgram(program);
            GL.GetProgram(program, GetProgramParameterName.LinkStatus, out int ok);
            if (ok == 0) throw new InvalidOperationException(GL.GetProgramInfoLog(program));
            vao = GL.GenVertexArray(); vertexBuffer = GL.GenBuffer(); indexBuffer = GL.GenBuffer();
            GL.BindVertexArray(vao);
            GL.BindBuffer(BufferTarget.ArrayBuffer, vertexBuffer);
            for (int i = 0; i < 4; i++) GL.EnableVertexAttribArray(i);
            GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, sizeof(Vertex), 0);
            GL.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, sizeof(Vertex), 12);
            GL.VertexAttribPointer(2, 4, VertexAttribPointerType.UnsignedByte, true, sizeof(Vertex), 20);
            GL.VertexAttribIPointer(3, 1, VertexAttribIntegerType.UnsignedInt, sizeof(Vertex), (nint)24);
        }
        catch { Dispose(); throw; }
        finally { if (vs != 0) GL.DeleteShader(vs); if (fs != 0) GL.DeleteShader(fs); }
    }

    private static int Compile(ShaderType type, string source)
    {
        int shader = GL.CreateShader(type);
        GL.ShaderSource(shader, source); GL.CompileShader(shader);
        GL.GetShader(shader, ShaderParameter.CompileStatus, out int ok);
        if (ok != 0) return shader;
        var message = GL.GetShaderInfoLog(shader);
        GL.DeleteShader(shader);
        throw new InvalidOperationException(message);
    }

    public void Dispose()
    {
        if (program != 0) GL.DeleteProgram(program);
        if (vao != 0) GL.DeleteVertexArray(vao);
        if (vertexBuffer != 0) GL.DeleteBuffer(vertexBuffer);
        if (indexBuffer != 0) GL.DeleteBuffer(indexBuffer);
        if (framebuffer != 0) GL.DeleteFramebuffer(framebuffer);
        if (texture != 0) GL.DeleteTexture(texture);
        if (picking != 0) GL.DeleteRenderbuffer(picking);
        if (depth != 0) GL.DeleteRenderbuffer(depth);
        program = vao = vertexBuffer = indexBuffer = framebuffer = texture = picking = depth = 0;
        width = height = 0; revision = -1; dirty = true;
    }

    private sealed class PreviewGlState : IDisposable
    {
        private readonly int draw = GL.GetInteger(GetPName.DrawFramebufferBinding), read = GL.GetInteger(GetPName.ReadFramebufferBinding);
        private readonly int shader = GL.GetInteger(GetPName.CurrentProgram), vao = GL.GetInteger(GetPName.VertexArrayBinding);
        private readonly int buffer = GL.GetInteger(GetPName.ArrayBufferBinding), rb = GL.GetInteger(GetPName.RenderbufferBinding);
        private readonly int unpack = GL.GetInteger(GetPName.PixelUnpackBufferBinding), unit = GL.GetInteger(GetPName.ActiveTexture);
        private readonly int depthFunc = GL.GetInteger(GetPName.DepthFunc);
        private readonly bool depthMask = GL.GetBoolean(GetPName.DepthWritemask);
        private readonly bool depth = GL.IsEnabled(EnableCap.DepthTest), cull = GL.IsEnabled(EnableCap.CullFace);
        private readonly bool blend = GL.IsEnabled(EnableCap.Blend), scissor = GL.IsEnabled(EnableCap.ScissorTest);
        private readonly int[] viewport = new int[4];
        private readonly bool[] colors = new bool[4];
        private readonly int tex, sampler;
        public PreviewGlState()
        {
            GL.GetInteger(GetPName.Viewport, viewport); GL.GetBoolean(GetPName.ColorWritemask, colors);
            GL.ActiveTexture(TextureUnit.Texture0);
            tex = GL.GetInteger(GetPName.TextureBinding2D); sampler = GL.GetInteger(GetPName.SamplerBinding);
        }
        public void Dispose()
        {
            GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, draw); GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, read);
            GL.Viewport(viewport[0], viewport[1], viewport[2], viewport[3]);
            GL.UseProgram(shader); GL.BindVertexArray(vao); GL.BindBuffer(BufferTarget.ArrayBuffer, buffer);
            GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, rb); GL.BindBuffer(BufferTarget.PixelUnpackBuffer, unpack);
            GL.ActiveTexture(TextureUnit.Texture0); GL.BindTexture(TextureTarget.Texture2D, tex); GL.BindSampler(0, sampler);
            GL.ActiveTexture((TextureUnit)unit);
            GL.DepthFunc((DepthFunction)depthFunc); GL.DepthMask(depthMask);
            GL.ColorMask(colors[0], colors[1], colors[2], colors[3]);
            Restore(EnableCap.DepthTest, depth); Restore(EnableCap.CullFace, cull);
            Restore(EnableCap.Blend, blend); Restore(EnableCap.ScissorTest, scissor);
        }
        private static void Restore(EnableCap cap, bool enabled) { if (enabled) GL.Enable(cap); else GL.Disable(cap); }
    }
}
