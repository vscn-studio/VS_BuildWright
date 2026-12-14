using Buildwright.Core;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Buildwright.Client;

internal enum MarkKind { Missing, Wrong, Extra, Direction, Data, Carving, Unknown, Remove, Add, Replace, Selected, Mixed, Suggestion }

internal readonly record struct DiffMark(int X, int Y, int Z, MarkKind Kind)
{
    internal static MarkKind Classify(DiffCell cell, MatchingMode mode)
    {
        if (cell.Kind == DiffKind.Missing) return MarkKind.Missing;
        if (cell.Kind == DiffKind.Extra) return MarkKind.Extra;
        if (cell.Kind == DiffKind.Unknown) return MarkKind.Unknown;
        if (cell.Detail == "Chisel voxel data differs") return MarkKind.Carving;
        if (cell.ExpectedCode == null && cell.ActualCode == null) return MarkKind.Data;
        if (mode == MatchingMode.Strict && cell.ExpectedCode != null && cell.ActualCode != null
            && DiffEngine.OnlyDirectionDiffers(cell.ExpectedCode, cell.ActualCode)) return MarkKind.Direction;
        return MarkKind.Wrong;
    }

    internal static (byte R, byte G, byte B) Color(MarkKind kind) => kind switch
    {
        MarkKind.Missing or MarkKind.Add => (48, 212, 255),
        MarkKind.Extra or MarkKind.Remove => (255, 136, 40),
        MarkKind.Direction or MarkKind.Mixed => (255, 232, 74),
        MarkKind.Data => (182, 135, 255),
        MarkKind.Carving or MarkKind.Replace => (255, 95, 209),
        MarkKind.Selected => (96, 255, 126),
        MarkKind.Suggestion => (255, 255, 255),
        MarkKind.Unknown => (205, 216, 222),
        _ => (255, 68, 68)
    };
}

internal sealed class BuildwrightDiffOutlineRenderer : IRenderer, IDisposable
{
    private readonly ICoreClientAPI capi;
    private readonly Matrixf model = new();
    private MeshRef? mesh;
    private BlockPos? origin;

    public double RenderOrder => 0.92;
    public int RenderRange => 9999;

    public BuildwrightDiffOutlineRenderer(ICoreClientAPI capi)
    {
        this.capi = capi;
        capi.Event.RegisterRenderer(this, EnumRenderStage.AfterOIT, "buildwright-diff-outlines");
    }

    internal bool Hidden { get; set; }
    private List<DiffMark> previous = [];
    public void SetBlocks(List<DiffMark> blocks, int dimension)
    {
        if (previous.SequenceEqual(blocks)) return;
        previous = blocks;
        mesh?.Dispose();
        mesh = null;
        origin = null;
        if (blocks.Count == 0) return;

        origin = new BlockPos(blocks.Min(pos => pos.X), blocks.Min(pos => pos.Y), blocks.Min(pos => pos.Z),
            dimension);
        var builder = new LineMeshBuilder();
        var missing = blocks.Where(p => p.Kind == MarkKind.Missing).ToHashSet();
        foreach (var pos in blocks)
        {
            builder.Kind = pos.Kind;
            if (pos.Kind == MarkKind.Missing)
            {
                // The opaque projection writes depth. Place small crosses on exposed faces only.
                foreach (var face in BlockFacing.ALLFACES)
                {
                    var n = face.Normali;
                    if (missing.Contains(new(pos.X + n.X, pos.Y + n.Y, pos.Z + n.Z, MarkKind.Missing))) continue;
                    float x = pos.X - origin.X + .5f + n.X * .503f;
                    float y = pos.Y - origin.Y + .5f + n.Y * .503f;
                    float z = pos.Z - origin.Z + .5f + n.Z * .503f;
                    if (n.X == 0) builder.Add(new(x - .13f, y, z), new(x + .13f, y, z));
                    if (n.Y == 0) builder.Add(new(x, y - .13f, z), new(x, y + .13f, z));
                    if (n.Z == 0) builder.Add(new(x, y, z - .13f), new(x, y, z + .13f));
                }
            }
            else AddCube(builder, pos.X - origin.X, pos.Y - origin.Y, pos.Z - origin.Z);
        }
        var data = builder.Build();
        mesh = capi.Render.UploadMesh(data);
        data.Dispose();
    }

    public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
    {
        if (stage != EnumRenderStage.AfterOIT || mesh?.Initialized != true || origin == null) return;
        var entity = capi.World.Player?.Entity;
        if (Hidden || entity == null || entity.Pos.Dimension != origin.dimension) return;
        var render = capi.Render;
        var camera = entity.CameraPos;
        model.Identity().Set(render.CameraMatrixOrigin)
            .Translate(origin.X - camera.X, origin.Y - camera.Y, origin.Z - camera.Z);
        var shader = render.GetEngineShader(EnumShaderProgram.Wireframe);
        shader.Use();
        render.GLEnableDepthTest();
        render.GLDepthMask(false);
        render.GlToggleBlend(true);
        shader.Uniform("origin", 0f, 0f, 0f);
        shader.Uniform("colorIn", ColorUtil.WhiteArgbVec);
        shader.Uniform("extraGlow", .25f);
        shader.UniformMatrix("projectionMatrix", render.CurrentProjectionMatrix);
        shader.UniformMatrix("modelViewMatrix", model.Values);
        try
        {
            render.LineWidth = 1.8f;
            render.RenderMesh(mesh);
        }
        finally
        {
            shader.Uniform("extraGlow", 0f);
            shader.Stop();
            render.LineWidth = 1.6f;
            render.GLDepthMask(true);
        }
    }

    private static void AddCube(LineMeshBuilder builder, float x, float y, float z)
    {
        const float inset = -.003f;
        var x0 = x + inset; var y0 = y + inset; var z0 = z + inset;
        var x1 = x + 1 - inset; var y1 = y + 1 - inset; var z1 = z + 1 - inset;
        var p000 = new Vec3f(x0, y0, z0); var p100 = new Vec3f(x1, y0, z0);
        var p010 = new Vec3f(x0, y1, z0); var p110 = new Vec3f(x1, y1, z0);
        var p001 = new Vec3f(x0, y0, z1); var p101 = new Vec3f(x1, y0, z1);
        var p011 = new Vec3f(x0, y1, z1); var p111 = new Vec3f(x1, y1, z1);
        if (builder.Kind == MarkKind.Extra)
        {
            builder.Add(p000, p110); builder.Add(p010, p100);
            builder.Add(p001, p111); builder.Add(p011, p101);
            builder.Add(p000, p011); builder.Add(p010, p001);
            builder.Add(p100, p111); builder.Add(p110, p101);
            builder.Add(p000, p101); builder.Add(p100, p001);
            builder.Add(p010, p111); builder.Add(p110, p011);
            return;
        }
        builder.Add(p000, p100); builder.Add(p100, p101); builder.Add(p101, p001); builder.Add(p001, p000);
        builder.Add(p010, p110); builder.Add(p110, p111); builder.Add(p111, p011); builder.Add(p011, p010);
        builder.Add(p000, p010); builder.Add(p100, p110); builder.Add(p101, p111); builder.Add(p001, p011);
    }

    public void Dispose()
    {
        capi.Event.UnregisterRenderer(this, EnumRenderStage.AfterOIT);
        mesh?.Dispose();
        mesh = null;
        origin = null;
    }

    private sealed class LineMeshBuilder
    {
        public MarkKind Kind;
        private readonly List<float> xyz = new();
        private readonly List<byte> rgba = new();
        private readonly List<int> indices = new();
        private readonly List<int> flags = new();

        public void Add(Vec3f start, Vec3f end)
        {
            var index = flags.Count;
            AddVertex(start); AddVertex(end);
            indices.Add(index); indices.Add(index + 1);
        }

        public MeshData Build() => new(false)
        {
            xyz = xyz.ToArray(), Rgba = rgba.ToArray(), Indices = indices.ToArray(), Flags = flags.ToArray(),
            VerticesCount = flags.Count, VerticesMax = flags.Count,
            IndicesCount = indices.Count, IndicesMax = indices.Count, mode = EnumDrawMode.Lines
        };

        private void AddVertex(Vec3f point)
        {
            xyz.Add(point.X); xyz.Add(point.Y); xyz.Add(point.Z);
            var color = DiffMark.Color(Kind);
            rgba.Add(color.R); rgba.Add(color.G); rgba.Add(color.B);
            rgba.Add(Kind == MarkKind.Missing ? (byte)165 : (byte)230);
            flags.Add(1 << 8);
        }
    }
}
