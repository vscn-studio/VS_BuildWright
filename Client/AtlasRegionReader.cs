using OpenTK.Graphics.OpenGL4;
using SkiaSharp;

namespace Buildwright.Client;

/// <summary>Reads a used rectangle from a runtime atlas. Row zero corresponds to OpenGL V=0.</summary>
internal sealed class AtlasRegionReader : IDisposable
{
    private readonly Dictionary<int, SKSizeI> sizes = [];
    private readonly int framebuffer = GL.GenFramebuffer();

    internal SKSizeI Size(int texture)
    {
        if (sizes.TryGetValue(texture, out var size)) return size;
        if (!GL.IsTexture(texture)) return default;
        int previous = GL.GetInteger(GetPName.TextureBinding2D);
        try
        {
            GL.BindTexture(TextureTarget.Texture2D, texture);
            GL.GetTexLevelParameter(TextureTarget.Texture2D, 0, GetTextureParameter.TextureWidth, out int width);
            GL.GetTexLevelParameter(TextureTarget.Texture2D, 0, GetTextureParameter.TextureHeight, out int height);
            return sizes[texture] = new(width, height);
        }
        finally { GL.BindTexture(TextureTarget.Texture2D, previous); }
    }

    internal static SKRectI Bounds(SKSizeI size, System.Numerics.Vector2 lo, System.Numerics.Vector2 hi)
    {
        int left = Math.Clamp((int)MathF.Floor(lo.X * size.Width), 0, size.Width - 1);
        int top = Math.Clamp((int)MathF.Floor(lo.Y * size.Height), 0, size.Height - 1);
        return new(left, top, Math.Clamp((int)MathF.Ceiling(hi.X * size.Width), left + 1, size.Width),
            Math.Clamp((int)MathF.Ceiling(hi.Y * size.Height), top + 1, size.Height));
    }

    internal SKBitmap? Read(int texture, SKRectI rect)
    {
        int previous = GL.GetInteger(GetPName.ReadFramebufferBinding), buffer = GL.GetInteger(GetPName.PixelPackBufferBinding);
        int alignment = GL.GetInteger(GetPName.PackAlignment), row = GL.GetInteger(GetPName.PackRowLength);
        int x = GL.GetInteger(GetPName.PackSkipPixels), y = GL.GetInteger(GetPName.PackSkipRows);
        try
        {
            GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, framebuffer);
            GL.FramebufferTexture2D(FramebufferTarget.ReadFramebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, texture, 0);
            if (GL.CheckFramebufferStatus(FramebufferTarget.ReadFramebuffer) != FramebufferErrorCode.FramebufferComplete) return null;
            GL.ReadBuffer(ReadBufferMode.ColorAttachment0);
            GL.BindBuffer(BufferTarget.PixelPackBuffer, 0);
            GL.PixelStore(PixelStoreParameter.PackAlignment, 4);
            GL.PixelStore(PixelStoreParameter.PackRowLength, 0);
            GL.PixelStore(PixelStoreParameter.PackSkipPixels, 0);
            GL.PixelStore(PixelStoreParameter.PackSkipRows, 0);
            var bitmap = new SKBitmap(rect.Width, rect.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            try
            {
                GL.ReadPixels(rect.Left, rect.Top, rect.Width, rect.Height, PixelFormat.Rgba, PixelType.UnsignedByte, bitmap.GetPixels());
                return bitmap;
            }
            catch { bitmap.Dispose(); throw; }
        }
        finally
        {
            GL.PixelStore(PixelStoreParameter.PackAlignment, alignment);
            GL.PixelStore(PixelStoreParameter.PackRowLength, row);
            GL.PixelStore(PixelStoreParameter.PackSkipPixels, x);
            GL.PixelStore(PixelStoreParameter.PackSkipRows, y);
            GL.BindBuffer(BufferTarget.PixelPackBuffer, buffer);
            GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, previous);
        }
    }

    public void Dispose() => GL.DeleteFramebuffer(framebuffer);
}
