using Buildwright.Client;
using Buildwright.Core;
using Newtonsoft.Json.Linq;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Windowing.GraphicsLibraryFramework;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

internal static class BlueprintPreviewRenderSmoke
{
    internal static unsafe void Run()
    {
        if (!GLFW.Init()) throw new InvalidOperationException("Cannot initialize GLFW");
        GLFW.WindowHint(WindowHintBool.Visible, false);
        var window = GLFW.CreateWindow(64, 64, "Preview test", null, null);
        try
        {
            if (window == null) throw new InvalidOperationException("Cannot create a GL context");
            GLFW.MakeContextCurrent(window);
            GL.LoadBindings(new GLFWBindingsContext());
            using var missing = new BlueprintPreviewRenderer();
            int warnings = 0;
            var logger = SpecialBlockMeshSmoke.Proxy<ILogger>((method, _) =>
            {
                if (method.Name == "Warning") warnings++;
                return null;
            });
            var world = SpecialBlockMeshSmoke.Proxy<IClientWorldAccessor>((method, args) =>
                method.Name == "GetBlock" ? new Block { BlockId = 2, Code = (AssetLocation)args[0]! }
                    : throw new NotSupportedException(method.Name));
            var api = SpecialBlockMeshSmoke.Proxy<ICoreClientAPI>((method, _) => method.Name switch
            {
                "get_Logger" => logger,
                "get_World" => world,
                _ => throw new NotSupportedException(method.Name)
            });
            missing.Load(api, new BlueprintDocument
            {
                Schematic = JObject.Parse("""
                    {SizeX:1, SizeY:2, SizeZ:1, Indices:[0,1048576], BlockIds:[1,2],
                     BlockCodes:{'2':'game:multiblock-monolithic-0-p1-0'}}
                    """)
            });
            if (!missing.Empty || warnings != 1) throw new InvalidOperationException("Missing models must be reported without creating geometry");

            GL.ActiveTexture(TextureUnit.Texture1);
            int previous = GL.GenTexture();
            GL.BindTexture(TextureTarget.Texture2D, previous);
            var first = Draw(false);
            var second = Draw(true);
            if (!first.SequenceEqual(second) || first[0] < 150 || first[2] < 35 || first[3] != 255)
                throw new InvalidOperationException($"Glass must reveal the red wall in either drawing order, got {string.Join(',', first)} and {string.Join(',', second)}");
            if (GL.GetInteger(GetPName.TextureBinding2D) != previous || GL.GetError() != OpenTK.Graphics.OpenGL4.ErrorCode.NoError)
                throw new InvalidOperationException("Preview changed the second texture unit or caused a GL error");
            GL.DeleteTexture(previous);
            Console.WriteLine($"GL preview passed on {GL.GetString(StringName.Version)}. Glass over wall RGBA {string.Join(',',first)}");
        }
        finally
        {
            if (window != null) GLFW.DestroyWindow(window);
            GLFW.Terminate();
        }
    }

    private static byte[] Draw(bool reversed)
    {
        var mesh = new MeshData(8, 12) { IndicesPerFace = 6 };
        foreach (int layer in reversed ? new[] { 1, 0 } : new[] { 0, 1 })
        {
            int start = mesh.VerticesCount;
            foreach (var (x, y) in new[] { (-1,-1), (1,-1), (1,1), (-1,1) })
                mesh.AddVertex(x, y, layer * .25f, .5f, .5f, -1);
            foreach (int i in new[] { 0, 1, 2, 0, 2, 3 }) mesh.AddIndex(start + i);
        }
        // Community meshes use the manifest order even when the glass is drawn first.
        mesh.TextureIndicesCount = 2;
        mesh.TextureIndices = reversed ? [1, 0] : [0, 1];
        using var renderer = new BlueprintPreviewRenderer();
        renderer.LoadCommunity(new(mesh, [[255,0,0,255], [0,0,255,51]],
            [new(0, "wall", 1, 1), new(1, "glass", 1, 1)]));
        mesh.Dispose();
        renderer.Render(32, 32, 0);
        renderer.Render(64, 64, 0);
        var pixels = new byte[64 * 64 * 4];
        int previous = GL.GetInteger(GetPName.TextureBinding2D);
        GL.BindTexture(TextureTarget.Texture2D, renderer.Texture);
        GL.GetTexImage(TextureTarget.Texture2D, 0, PixelFormat.Rgba, PixelType.UnsignedByte, pixels);
        GL.BindTexture(TextureTarget.Texture2D, previous);
        return pixels.AsSpan((32 * 64 + 32) * 4, 4).ToArray();
    }
}
