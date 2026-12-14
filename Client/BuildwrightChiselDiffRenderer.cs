using Buildwright.Core;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Buildwright.Client;

internal sealed class BuildwrightChiselDiffRenderer : IRenderer
{
    private readonly ICoreClientAPI capi;
    private readonly Matrixf model = new();
    private MeshRef? faceMesh, gridMesh, selectionMesh, suggestionMesh;
    private ChiselSuggestion? suggestion;
    private BlockPos? focus;
    private ChiselGuide? guide;
    private BlockFacing? side;
    private ChiselBrush brush;
    private ChiselStroke? stroke;
    private VoxelPoint cursor;
    private int rotation;
    public BuildwrightControlHudSnapshot? Hint { get; private set; }

    public double RenderOrder => 0.92;
    public int RenderRange => 9999;

    public BuildwrightChiselDiffRenderer(ICoreClientAPI capi)
    {
        this.capi = capi;
        capi.Event.RegisterRenderer(this, EnumRenderStage.AfterOIT, "buildwright-chisel-diff");
    }

    public void ClearFocus()
    {
        focus = null;
        Hint = null;
    }

    public void Focus(BlockSelection selection, ChiselGuide next, ChiselBrush tool, VoxelPoint point)
    {
        bool sameBlock = focus?.Equals(selection.Position) == true;
        var face = ChiselGuide.WorkFace(capi.World.Player.Entity.CameraPos, selection.Position, sameBlock ? side : null);
        bool refreshSuggestion = !sameBlock || guide != next || side != face ||
            brush.Paint != tool.Paint || (brush.Size == 0) != (tool.Size == 0);
        bool sizeChanged = brush.Size != tool.Size;
        bool changed = refreshSuggestion || sizeChanged;
        if (changed)
        {
            focus = selection.Position.Copy();
            guide = next;
            side = face;
            brush = tool;
            faceMesh?.Dispose();
            gridMesh?.Dispose();
            var (faces, grid) = SurfaceMeshes(next, side, tool.Size);
            faceMesh = faces == null ? null : capi.Render.UploadMesh(faces);
            gridMesh = grid == null ? null : capi.Render.UploadMesh(grid);
        }
        if (refreshSuggestion)
        {
            suggestionMesh?.Dispose();
            suggestionMesh = null;
            suggestion = tool.Size > 0 ? next.Recommend(face, tool.Paint) : null;
            if (suggestion is { } step)
            {
                var edges = new Dictionary<Edge, ChiselVoxelDiffKind>();
                var p = step.Stroke.Start;
                AddBoxEdges(edges, p.X, p.Y, p.Z, step.Size, step.Stroke.Kind);
                var marker = BuildMesh(edges, 240);
                Array.Fill(marker.Rgba, (byte)255);
                suggestionMesh = capi.Render.UploadMesh(marker);
            }
        }
        // Use the real hit face for the actual stroke, even while the suggested work plane is locked.
        var hit = next.Stroke(point, selection.Face, tool);
        int turn = side!.Axis == EnumAxis.Y ? (int)Math.Round(capi.Input.MouseYaw / (Math.PI / 2)) & 3 : 0;
        if (!changed && hit == stroke && cursor == point && rotation == turn) return;
        if (sizeChanged || (stroke is { Mixed: true }) != (hit is { Mixed: true }))
        {
            selectionMesh?.Dispose();
            selectionMesh = tool.Size > 0 ? capi.Render.UploadMesh(SelectionMesh(tool.Size, hit is { Mixed: true })) : null;
        }
        cursor = point;
        rotation = turn;
        stroke = hit;
        Hint = Describe(next, hit);
    }

    // Inset bands stay visible inside both the native black outline and a coincident white suggestion.
    // Geometry keeps the border legible even on GPUs that clamp OpenGL line width to one pixel.
    internal static MeshData SelectionMesh(int size, bool mixed)
    {
        var color = DiffMark.Color(mixed ? MarkKind.Mixed : MarkKind.Selected);
        var xyz = new List<float>();
        var rgba = new List<byte>();
        var indices = new List<int>();
        float band = Math.Min(.105f, .18f / size);
        foreach (var face in BlockFacing.ALLFACES)
        {
            var n = face.Normali;
            bool reverse = n.X - n.Y + n.Z < 0;
            int Ring(float inset, bool dark, byte alpha)
            {
                int first = xyz.Count / 3;
                for (int i = 0; i < 4; i++)
                {
                    float u = i is 1 or 2 ? 1 - inset : inset;
                    float v = i >= 2 ? 1 - inset : inset;
                    xyz.Add((size * (n.X == 0 ? u : Math.Max(0, n.X))) / 16f);
                    xyz.Add((size * (n.Y == 0 ? (n.X == 0 ? v : u) : Math.Max(0, n.Y))) / 16f);
                    xyz.Add((size * (n.Z == 0 ? v : Math.Max(0, n.Z))) / 16f);
                    rgba.Add(dark ? (byte)10 : color.R);
                    rgba.Add(dark ? (byte)20 : color.G);
                    rgba.Add(dark ? (byte)12 : color.B);
                    rgba.Add(alpha);
                }
                return first;
            }
            void Quad(int a, int b, int c, int d)
            {
                if (reverse) (b, d) = (d, b);
                indices.AddRange([a, b, c, a, c, d]);
            }
            void Border(float outer, float inner, bool dark)
            {
                int a = Ring(outer, dark, 255), b = Ring(inner, dark, 255);
                for (int i = 0; i < 4; i++)
                {
                    int j = (i + 1) % 4;
                    Quad(a + i, a + j, b + j, b + i);
                }
            }
            Border(band * .55f, band * 1.55f, false);
            Border(band * 1.55f, band * 2, true);
            int center = Ring(band * 2, false, 42);
            Quad(center, center + 1, center + 2, center + 3);
        }
        int count = xyz.Count / 3;
        return new MeshData(false)
        {
            xyz = xyz.ToArray(), Rgba = rgba.ToArray(), Flags = Enumerable.Repeat(2 << 8, count).ToArray(),
            Indices = indices.ToArray(), VerticesCount = count, VerticesMax = count,
            IndicesCount = indices.Count, IndicesMax = indices.Count, mode = EnumDrawMode.Triangles
        };
    }

    private BuildwrightControlHudSnapshot Describe(ChiselGuide data, ChiselStroke? hit)
    {
        BuildwrightControlHudSegment Segment(ChiselVoxelDiffKind kind, string key, int count)
        {
            var color = Color(kind);
            return new(BuildwrightLang.Get("ui.chisel." + key, count), [color.R / 255d, color.G / 255d, color.B / 255d, 1]);
        }
        var lines = new List<BuildwrightControlHudLine>();
        if (brush.Size > 0)
        {
            var rgb = DiffMark.Color(hit is { Mixed: true } ? MarkKind.Mixed : MarkKind.Selected);
            lines.Add(new(true, [new(BuildwrightLang.Get("ui.chisel.selected", brush.Size),
                [rgb.R / 255d, rgb.G / 255d, rgb.B / 255d, 1])]));
        }
        if (data.Extra + data.Missing + data.Material == 0)
            lines.Add(BuildwrightControlHudLine.Title(BuildwrightLang.Get("ui.chisel.matched")));
        else
        {
            var parts = new List<BuildwrightControlHudSegment>();
            if (data.Extra > 0) parts.Add(Segment(ChiselVoxelDiffKind.Extra, "remove", data.Extra));
            if (data.Missing > 0) parts.Add(Segment(ChiselVoxelDiffKind.Missing, "add", data.Missing));
            if (data.Material > 0) parts.Add(Segment(ChiselVoxelDiffKind.Material, "replace", data.Material));
            lines.Add(BuildwrightControlHudLine.Normal(parts.ToArray()));
            if (suggestion is { } step)
            {
                string action = step.Stroke.Kind switch
                {
                    ChiselVoxelDiffKind.Extra => "cut", ChiselVoxelDiffKind.Missing => "fill", _ => "paint"
                };
                lines.Add(BuildwrightControlHudLine.Title(BuildwrightLang.Get("ui.chisel." + action, step.Size, step.Count)));
            }
            else if (brush.Size > 0)
            {
                string key = !data.Surface(side!).Any() ? "turn" :
                    brush.Paint ? "reshape" : data.Surface(side!).Any(s => s.Kind == ChiselVoxelDiffKind.Material)
                        ? "refill" : "support";
                lines.Add(BuildwrightControlHudLine.Title(BuildwrightLang.Get("ui.chisel." + key)));
            }
            if (hit is { Mixed: true })
                lines.Add(BuildwrightControlHudLine.Normal(new BuildwrightControlHudSegment(
                    BuildwrightLang.Get("ui.chisel.smaller"), [1, .91, .29, 1])));
            else if ((suggestion?.Stroke ?? hit)?.Material is int id && (uint)id < capi.World.Blocks.Count && capi.World.GetBlock(id) is { Id: > 0 } block)
                lines.Add(BuildwrightControlHudLine.Title(new ItemStack(block).GetName()));
        }
        var map = faceMesh == null ? null : new ChiselFaceMap(data, side!, rotation, suggestion,
            cursor, brush.Size, hit is { Mixed: true });
        return new(lines, map);
    }

    internal static (MeshData? Faces, MeshData? Grid) SurfaceMeshes(ChiselGuide data, BlockFacing face, int size)
    {
        var edges = new Dictionary<Edge, ChiselVoxelDiffKind>();
        var vertices = new List<float>();
        var colors = new List<byte>();
        var indices = new List<int>();
        int stride = Math.Max(1, size);
        foreach (var (point, kind) in data.Surface(face))
        {
            var a = face == BlockFacing.EAST || face == BlockFacing.UP || face == BlockFacing.SOUTH
                ? point.Step(face, 1) : point;
            var u = face.Axis == EnumAxis.X ? BlockFacing.UP : BlockFacing.EAST;
            var v = face.Axis == EnumAxis.Z ? BlockFacing.UP : BlockFacing.SOUTH;
            var b = a.Step(u, 1);
            var d = a.Step(v, 1);
            var c = b.Step(v, 1);
            var color = Color(kind);
            int start = vertices.Count / 3;
            void Corner(VoxelPoint p)
            {
                vertices.Add(p.X / 16f); vertices.Add(p.Y / 16f); vertices.Add(p.Z / 16f);
                colors.Add(color.R); colors.Add(color.G); colors.Add(color.B); colors.Add(76);
            }
            Corner(a); Corner(b); Corner(c); Corner(d);
            indices.AddRange([start, start + 1, start + 2, start, start + 2, start + 3]);
            // A shared edge within a larger brush is omitted unless it separates two actions.
            void Border(VoxelPoint p, VoxelPoint q, BlockFacing perpendicular)
            {
                var edge = new Edge(p, q);
                int coordinate = perpendicular.Axis == EnumAxis.X ? p.X : perpendicular.Axis == EnumAxis.Y ? p.Y : p.Z;
                if (coordinate % stride != 0 && edges.TryGetValue(edge, out var other) && other == kind)
                    edges.Remove(edge);
                else AddEdge(edges, p, q, kind);
            }
            Border(a, b, v); Border(b, c, u); Border(c, d, v); Border(d, a, u);
        }
        if (indices.Count == 0) return (null, null);
        int count = vertices.Count / 3;
        var faces = new MeshData(false)
        {
            xyz = vertices.ToArray(), Rgba = colors.ToArray(), Flags = new int[count],
            Indices = indices.ToArray(), VerticesCount = count, VerticesMax = count,
            IndicesCount = indices.Count, IndicesMax = indices.Count, mode = EnumDrawMode.Triangles
        };
        return (faces, BuildMesh(edges, 150));
    }

    public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
    {
        var pos = focus;
        if (stage != EnumRenderStage.AfterOIT || pos == null || capi.World.Player?.Entity is not { } entity
            || entity.Pos.Dimension != pos.dimension || (faceMesh == null && selectionMesh == null)) return;
        var render = capi.Render;
        var camera = entity.CameraPos;
        model.Identity().Set(render.CameraMatrixOrigin)
            .Translate(pos.X - camera.X, pos.Y - camera.Y, pos.Z - camera.Z);
        var shader = render.GetEngineShader(EnumShaderProgram.Wireframe);
        shader.Use();
        try
        {
            render.GLEnableDepthTest();
            render.GLDepthMask(false);
            render.GlToggleBlend(true);
            render.GlDisableCullFace();
            shader.Uniform("origin", 0f, 0f, 0f);
            shader.Uniform("colorIn", ColorUtil.WhiteArgbVec);
            shader.Uniform("extraGlow", 0.35f);
            shader.UniformMatrix("projectionMatrix", render.CurrentProjectionMatrix);
            shader.UniformMatrix("modelViewMatrix", model.Values);
            render.LineWidth = 1f;
            if (faceMesh != null) render.RenderMesh(faceMesh);
            if (gridMesh != null) render.RenderMesh(gridMesh);
            if (suggestionMesh != null)
            {
                render.LineWidth = 3.5f;
                render.RenderMesh(suggestionMesh);
            }
            if (selectionMesh != null)
            {
                render.GlEnableCullFace();
                shader.UniformMatrix("modelViewMatrix", model.Translate(cursor.X / 16f, cursor.Y / 16f, cursor.Z / 16f).Values);
                shader.Uniform("extraGlow", .65f);
                render.RenderMesh(selectionMesh);
            }
        }
        finally
        {
            shader.Uniform("extraGlow", 0f);
            shader.Stop();
            render.LineWidth = 1.6f;
            render.GlEnableCullFace();
            render.GLDepthMask(true);
        }
    }

    public void Dispose()
    {
        capi.Event.UnregisterRenderer(this, EnumRenderStage.AfterOIT);
        faceMesh?.Dispose();
        gridMesh?.Dispose();
        selectionMesh?.Dispose();
        suggestionMesh?.Dispose();
    }

    private static void AddBoxEdges(IDictionary<Edge, ChiselVoxelDiffKind> edges, int x, int y, int z,
        int size, ChiselVoxelDiffKind kind)
    {
        var p000 = new VoxelPoint(x, y, z); var p100 = new VoxelPoint(x + size, y, z);
        var p010 = new VoxelPoint(x, y + size, z); var p110 = new VoxelPoint(x + size, y + size, z);
        var p001 = new VoxelPoint(x, y, z + size); var p101 = new VoxelPoint(x + size, y, z + size);
        var p011 = new VoxelPoint(x, y + size, z + size); var p111 = new VoxelPoint(x + size, y + size, z + size);
        AddEdge(edges, p000, p100, kind); AddEdge(edges, p100, p101, kind);
        AddEdge(edges, p101, p001, kind); AddEdge(edges, p001, p000, kind);
        AddEdge(edges, p010, p110, kind); AddEdge(edges, p110, p111, kind);
        AddEdge(edges, p111, p011, kind); AddEdge(edges, p011, p010, kind);
        AddEdge(edges, p000, p010, kind); AddEdge(edges, p100, p110, kind);
        AddEdge(edges, p101, p111, kind); AddEdge(edges, p001, p011, kind);
    }

    private static void AddEdge(IDictionary<Edge, ChiselVoxelDiffKind> edges, VoxelPoint start, VoxelPoint end,
        ChiselVoxelDiffKind kind)
    {
        var edge = new Edge(start, end);
        if (!edges.TryGetValue(edge, out var existing) || Priority(kind) > Priority(existing)) edges[edge] = kind;
    }

    private static MeshData BuildMesh(IReadOnlyDictionary<Edge, ChiselVoxelDiffKind> edges, byte? alphaOverride = null)
    {
        var xyz = new float[edges.Count * 6];
        var rgba = new byte[edges.Count * 8];
        var indices = new int[edges.Count * 2];
        var flags = new int[edges.Count * 2];
        var edgeIndex = 0;
        foreach (var pair in edges)
        {
            var vertex = edgeIndex * 2;
            AddPoint(xyz, vertex, pair.Key.Start);
            AddPoint(xyz, vertex + 1, pair.Key.End);
            var color = Color(pair.Value);
            for (var offset = 0; offset < 2; offset++)
            {
                var rgbaIndex = (vertex + offset) * 4;
                rgba[rgbaIndex] = color.R; rgba[rgbaIndex + 1] = color.G;
                rgba[rgbaIndex + 2] = color.B; rgba[rgbaIndex + 3] = alphaOverride ?? 116;
                indices[vertex + offset] = vertex + offset;
                flags[vertex + offset] = 1 << 8;
            }
            edgeIndex++;
        }
        return new MeshData(false)
        {
            xyz = xyz,
            Rgba = rgba,
            Indices = indices,
            Flags = flags,
            VerticesCount = flags.Length,
            VerticesMax = flags.Length,
            IndicesCount = indices.Length,
            IndicesMax = indices.Length,
            mode = EnumDrawMode.Lines
        };
    }

    private static void AddPoint(float[] xyz, int vertex, VoxelPoint point)
    {
        var index = vertex * 3;
        xyz[index] = point.X / 16f;
        xyz[index + 1] = point.Y / 16f;
        xyz[index + 2] = point.Z / 16f;
    }

    private static int Priority(ChiselVoxelDiffKind kind) => kind switch
    {
        ChiselVoxelDiffKind.Material => 3,
        ChiselVoxelDiffKind.Extra => 2,
        _ => 1
    };

    internal static (byte R, byte G, byte B) Color(ChiselVoxelDiffKind kind) => kind switch
    {
        ChiselVoxelDiffKind.Extra => DiffMark.Color(MarkKind.Remove),
        ChiselVoxelDiffKind.Material => DiffMark.Color(MarkKind.Replace),
        _ => DiffMark.Color(MarkKind.Add)
    };

    private readonly record struct Edge
    {
        public VoxelPoint Start { get; }
        public VoxelPoint End { get; }

        public Edge(VoxelPoint first, VoxelPoint second)
        {
            if (first.X <= second.X && first.Y <= second.Y && first.Z <= second.Z) { Start = first; End = second; }
            else { Start = second; End = first; }
        }
    }


}
