using System.Numerics;
using System.Runtime.InteropServices;
using Buildwright.Core;
using Newtonsoft.Json.Linq;
using OpenTK.Graphics.OpenGL4;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace Buildwright.Client;

/// <summary>One cached, textured model. Only the camera changes during rotation.</summary>
internal sealed class BlueprintPreviewRenderer : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Vertex(Vector3 Position, Vector2 UV, uint Color);
    private readonly record struct Batch(int Texture, int Start, int Count);
    private readonly List<Batch> batches = [];
    private readonly List<int> ownedTextures = [];
    private int program, vao, vertexBuffer, indexBuffer, framebuffer, texture, opaqueTexture, depth;
    private int width, height;
    private Vector3 center;
    private float radius;
    public int Texture => texture;
    public bool Empty => batches.Count == 0;

    public void Load(ICoreClientAPI api, BlueprintDocument document)
    {
        var schematic = MeshSchematic(document);
        using var state = new PreviewGlState();
        EnsureProgram();
        var missing = new Dictionary<int, int>();
        Upload(visit => BuildwrightGhostMesh.VisitEditorCells(api, schematic, document, (packed, id, mesh) =>
        {
            if (mesh == null) missing[id] = missing.GetValueOrDefault(id) + 1;
            else visit(packed, mesh);
        }));
        if (missing.Count > 0)
        {
            var examples = missing.OrderByDescending(pair => pair.Value).Take(8)
                .Select(pair => $"{schematic.BlockCodes.GetValueOrDefault(pair.Key)?.ToString() ?? $"#{pair.Key}"} × {pair.Value}");
            api.Logger.Warning("[buildwright] Preview {0} skipped {1} cells without meshes ({2})",
                document.Metadata.Name, missing.Values.Sum(), string.Join(", ", examples));
        }
    }

    internal void LoadCommunity(CommunityPreview preview)
    {
        using var state = new PreviewGlState();
        EnsureProgram();
        GL.BindBuffer(BufferTarget.PixelUnpackBuffer, 0);
        for (int i = 0; i < preview.Atlases.Length; i++)
        {
            var atlas = preview.Atlases[i];
            int id = GL.GenTexture();
            ownedTextures.Add(id);
            GL.BindTexture(TextureTarget.Texture2D, id);
            GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8, atlas.Width, atlas.Height, 0,
                PixelFormat.Rgba, PixelType.UnsignedByte, preview.Pixels[i]);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
        }
        preview.Mesh.TextureIds = ownedTextures.ToArray();
        Upload(visit => visit(0, preview.Mesh));
    }

    public void Render(int w, int h, float yaw)
    {
        if (Empty) return;
        using var state = new PreviewGlState();
        if (width != w || height != h) Resize(w, h);
        Draw(yaw);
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

    private unsafe void Upload(Action<Action<uint, MeshData>> visit)
    {
        var vertices = new List<Vertex>();
        var indices = new Dictionary<int, List<int>>();
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        batches.Clear();
        visit((packed, mesh) =>
        {
            // Empty helpers and unavailable models have no visible extent in the thumbnail.
            if (mesh is not { VerticesCount: > 0, IndicesCount: > 0, IndicesPerFace: > 0 }) return;
            var cell = BlueprintCell.From(BlueprintEditor.Unpack(packed));
            var offset = new Vector3(cell.X, cell.Y, cell.Z);
            if (vertices.Count + mesh.VerticesCount > 1_000_000)
                throw new InvalidDataException("Model exceeds thumbnail vertex budget.");
            int start = vertices.Count;
            for (int i = 0; i < mesh.VerticesCount; i++)
            {
                var p = offset + new Vector3(mesh.xyz[i * 3], mesh.xyz[i * 3 + 1], mesh.xyz[i * 3 + 2]);
                var uv = mesh.Uv == null ? default : new Vector2(mesh.Uv[i * 2], mesh.Uv[i * 2 + 1]);
                uint color = mesh.Rgba == null ? uint.MaxValue : BitConverter.ToUInt32(mesh.Rgba, i * 4);
                vertices.Add(new(p, uv, color));
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
            for (int i = 0; i < mesh.IndicesCount; i += mesh.IndicesPerFace)
            {
                int face = i / mesh.IndicesPerFace;
                int atlas = 0;
                if (mesh.TextureIds is { Length: > 0 })
                    atlas = face < mesh.TextureIndicesCount ? mesh.TextureIds[mesh.TextureIndices[face]] : mesh.TextureIds[0];
                if (!indices.TryGetValue(atlas, out var list)) indices[atlas] = list = [];
                int end = Math.Min(i + mesh.IndicesPerFace, mesh.IndicesCount);
                for (int k = i; k < end; k++) list.Add(start + mesh.Indices[k]);
            }
        });
        if (vertices.Count == 0) return;
        center = (min + max) * .5f;
        radius = Math.Max(.6f, (max - min).Length() * .5f);
        GL.BindVertexArray(vao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, vertexBuffer);
        fixed (Vertex* data = CollectionsMarshal.AsSpan(vertices))
            GL.BufferData(BufferTarget.ArrayBuffer, vertices.Count * (nint)sizeof(Vertex), (nint)data, BufferUsageHint.StaticDraw);
        GL.BindBuffer(BufferTarget.ElementArrayBuffer, indexBuffer);
        int count = indices.Values.Sum(v => v.Count);
        GL.BufferData(BufferTarget.ElementArrayBuffer, count * (nint)sizeof(int), IntPtr.Zero, BufferUsageHint.StaticDraw);
        int first = 0;
        foreach (var (atlas, list) in indices)
        {
            fixed (int* data = CollectionsMarshal.AsSpan(list))
                GL.BufferSubData(BufferTarget.ElementArrayBuffer, first * (nint)sizeof(int), list.Count * (nint)sizeof(int), (nint)data);
            batches.Add(new(atlas, first, list.Count));
            first += list.Count;
        }
    }

    private void Draw(float yaw)
    {
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffer);
        GL.Viewport(0, 0, width, height);
        GL.Disable(EnableCap.ScissorTest);
        GL.Disable(EnableCap.Blend);
        GL.Disable(EnableCap.CullFace);
        GL.Enable(EnableCap.DepthTest);
        GL.DepthFunc(DepthFunction.Less);
        GL.DepthMask(true);
        GL.ColorMask(true, true, true, true);
        GL.ClearBuffer(ClearBuffer.Color, 0, new float[4]);
        GL.Disable(EnableCap.StencilTest);
        float far = 1;
        GL.ClearBuffer(ClearBuffer.Depth, 0, ref far);
        float cs = MathF.Cos(yaw), sn = MathF.Sin(yaw);
        const float pitch = .48f;
        Vector3 right = new(cs, 0, -sn);
        Vector3 up = new(-sn * MathF.Sin(pitch), MathF.Cos(pitch), -cs * MathF.Sin(pitch));
        // GUI texture coordinates start at the top, while the framebuffer starts at the bottom.
        float diameter = Math.Min(width, height) * .94f / radius;
        Vector2 scale = new(diameter / width, -diameter / height);
        GL.UseProgram(program);
        void Vec3(string name, Vector3 v) => GL.Uniform3(GL.GetUniformLocation(program, name), v.X, v.Y, v.Z);
        Vec3("center", center); Vec3("right", right); Vec3("up", up);
        GL.Uniform1(GL.GetUniformLocation(program, "depthRange"), radius + 2);
        GL.Uniform2(GL.GetUniformLocation(program, "scale"), scale.X, scale.Y);
        GL.Uniform1(GL.GetUniformLocation(program, "atlas"), 0);
        GL.Uniform1(GL.GetUniformLocation(program, "opaqueScene"), 1);
        GL.BindSampler(0, 0);
        GL.BindSampler(1, 0);
        GL.BindVertexArray(vao);
        // A pane has a front and a back face, often with more panes behind it.
        // Composite the nearest translucent surface over a stable opaque image.
        // Depth testing then works independently of atlas and face order.
        GL.ActiveTexture(TextureUnit.Texture1);
        GL.BindTexture(TextureTarget.Texture2D, opaqueTexture);
        GL.ActiveTexture(TextureUnit.Texture0);
        DrawBatches(0);
        GL.ActiveTexture(TextureUnit.Texture1);
        GL.CopyTexSubImage2D(TextureTarget.Texture2D, 0, 0, 0, 0, 0, width, height);
        GL.ActiveTexture(TextureUnit.Texture0);
        DrawBatches(1);
    }

    private void DrawBatches(int translucent)
    {
        GL.Uniform1(GL.GetUniformLocation(program, "translucent"), translucent);
        foreach (var batch in batches)
        {
            GL.BindTexture(TextureTarget.Texture2D, batch.Texture);
            GL.Uniform1(GL.GetUniformLocation(program, "textured"), batch.Texture == 0 ? 0 : 1);
            GL.DrawElements(PrimitiveType.Triangles, batch.Count, DrawElementsType.UnsignedInt, batch.Start * (nint)sizeof(int));
        }
    }

    private void Resize(int w, int h)
    {
        if (framebuffer == 0)
        {
            framebuffer = GL.GenFramebuffer(); texture = GL.GenTexture(); opaqueTexture = GL.GenTexture();
            depth = GL.GenRenderbuffer();
        }
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffer);
        GL.BindBuffer(BufferTarget.PixelUnpackBuffer, 0);
        foreach (int id in new[] { texture, opaqueTexture })
        {
            GL.BindTexture(TextureTarget.Texture2D, id);
            GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8, w, h, 0, PixelFormat.Rgba, PixelType.UnsignedByte, IntPtr.Zero);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
        }
        GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, texture, 0);
        void Attach(int buffer, RenderbufferStorage format, FramebufferAttachment attachment)
        {
            GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, buffer);
            GL.RenderbufferStorage(RenderbufferTarget.Renderbuffer, format, w, h);
            GL.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, attachment, RenderbufferTarget.Renderbuffer, buffer);
        }
        Attach(depth, RenderbufferStorage.DepthComponent24, FramebufferAttachment.DepthAttachment);
        GL.DrawBuffer(DrawBufferMode.ColorAttachment0);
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
            uniform vec3 center, right, up;
            uniform vec2 scale;
            uniform float depthRange;
            out vec3 pos;
            out vec2 texcoord;
            out vec4 tint;
            void main() {
                vec3 d = position - center;
                gl_Position = vec4(vec2(dot(d,right), dot(d,up))*scale, -dot(d,cross(right,up))/depthRange, 1);
                pos = position; texcoord = uv; tint = color;
            }
            """;
        const string fragmentSource = """
            #version 330 core
            in vec3 pos; in vec2 texcoord; in vec4 tint;
            uniform sampler2D atlas, opaqueScene;
            uniform int textured, translucent;
            layout(location=0) out vec4 color;
            void main() {
                vec4 c = tint;
                if (textured != 0) c *= texture(atlas, texcoord);
                if (c.a < .05 || (c.a < .995) != (translucent != 0)) discard;
                vec3 n = normalize(cross(dFdy(pos), dFdx(pos)));
                color = vec4(c.rgb * (.72 + .28 * dot(n, normalize(vec3(.4,.9,.6)))), c.a);
                if (translucent != 0) {
                    vec4 background = texelFetch(opaqueScene, ivec2(gl_FragCoord.xy), 0);
                    float behind = background.a * (1.0 - c.a);
                    color = vec4((color.rgb * c.a + background.rgb * behind) / (c.a + behind), c.a + behind);
                }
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
            for (int i = 0; i < 3; i++) GL.EnableVertexAttribArray(i);
            GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, sizeof(Vertex), 0);
            GL.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, sizeof(Vertex), 12);
            GL.VertexAttribPointer(2, 4, VertexAttribPointerType.UnsignedByte, true, sizeof(Vertex), 20);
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
        foreach (var id in ownedTextures) GL.DeleteTexture(id);
        ownedTextures.Clear();
        if (program != 0) GL.DeleteProgram(program);
        if (vao != 0) GL.DeleteVertexArray(vao);
        if (vertexBuffer != 0) GL.DeleteBuffer(vertexBuffer);
        if (indexBuffer != 0) GL.DeleteBuffer(indexBuffer);
        if (framebuffer != 0) GL.DeleteFramebuffer(framebuffer);
        if (texture != 0) GL.DeleteTexture(texture);
        if (opaqueTexture != 0) GL.DeleteTexture(opaqueTexture);
        if (depth != 0) GL.DeleteRenderbuffer(depth);
        program = vao = vertexBuffer = indexBuffer = framebuffer = texture = opaqueTexture = depth = 0;
        width = height = 0; batches.Clear();
    }

    private sealed class PreviewGlState : IDisposable
    {
        private readonly int draw = GL.GetInteger(GetPName.DrawFramebufferBinding), read = GL.GetInteger(GetPName.ReadFramebufferBinding);
        private readonly int shader = GL.GetInteger(GetPName.CurrentProgram), vao = GL.GetInteger(GetPName.VertexArrayBinding);
        private readonly int buffer = GL.GetInteger(GetPName.ArrayBufferBinding), rb = GL.GetInteger(GetPName.RenderbufferBinding);
        private readonly int unpack = GL.GetInteger(GetPName.PixelUnpackBufferBinding), unit = GL.GetInteger(GetPName.ActiveTexture);
        private readonly int depthFunc = GL.GetInteger(GetPName.DepthFunc);
        private readonly bool depthMask = GL.GetBoolean(GetPName.DepthWritemask);
        private readonly bool stencil = GL.IsEnabled(EnableCap.StencilTest);
        private readonly bool depth = GL.IsEnabled(EnableCap.DepthTest), cull = GL.IsEnabled(EnableCap.CullFace);
        private readonly bool blend = GL.IsEnabled(EnableCap.Blend), scissor = GL.IsEnabled(EnableCap.ScissorTest);
        private readonly int[] viewport = new int[4];
        private readonly bool[] colors = new bool[4];
        private readonly int tex, sampler, tex1, sampler1;
        public PreviewGlState()
        {
            GL.GetInteger(GetPName.Viewport, viewport); GL.GetBoolean(GetPName.ColorWritemask, colors);
            GL.ActiveTexture(TextureUnit.Texture1);
            tex1 = GL.GetInteger(GetPName.TextureBinding2D); sampler1 = GL.GetInteger(GetPName.SamplerBinding);
            GL.ActiveTexture(TextureUnit.Texture0);
            tex = GL.GetInteger(GetPName.TextureBinding2D); sampler = GL.GetInteger(GetPName.SamplerBinding);
        }
        public void Dispose()
        {
            GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, draw); GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, read);
            GL.Viewport(viewport[0], viewport[1], viewport[2], viewport[3]);
            GL.UseProgram(shader); GL.BindVertexArray(vao); GL.BindBuffer(BufferTarget.ArrayBuffer, buffer);
            GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, rb); GL.BindBuffer(BufferTarget.PixelUnpackBuffer, unpack);
            GL.ActiveTexture(TextureUnit.Texture1); GL.BindTexture(TextureTarget.Texture2D, tex1); GL.BindSampler(1, sampler1);
            GL.ActiveTexture(TextureUnit.Texture0); GL.BindTexture(TextureTarget.Texture2D, tex); GL.BindSampler(0, sampler);
            GL.ActiveTexture((TextureUnit)unit);
            GL.DepthFunc((DepthFunction)depthFunc); GL.DepthMask(depthMask);
            GL.ColorMask(colors[0], colors[1], colors[2], colors[3]);
            Restore(EnableCap.StencilTest, stencil);
            Restore(EnableCap.DepthTest, depth); Restore(EnableCap.CullFace, cull);
            Restore(EnableCap.Blend, blend); Restore(EnableCap.ScissorTest, scissor);
        }
        private static void Restore(EnableCap cap, bool enabled) { if (enabled) GL.Enable(cap); else GL.Disable(cap); }
    }
}
