// SPDX-License-Identifier: GPL-3.0-or-later
namespace Microsoft.Xna.Framework
{
    public struct Vector2 { public Vector2(float x, float y) { } }
    public struct Vector3 { public float X, Y, Z; }
    public struct Vector4 { }
    public struct Color
    {
        public static Color White;
        public Color(byte r, byte g, byte b, byte a) { }
    }
}

namespace Microsoft.Xna.Framework.Graphics
{
    public interface IVertexType { VertexDeclaration VertexDeclaration { get; } }
    public class VertexDeclaration { public VertexDeclaration(params VertexElement[] elements) { } }
    public class VertexElement { public VertexElement(int offset, VertexElementFormat format, VertexElementUsage usage, int index) { } }
    public enum VertexElementFormat { Vector2, Vector3, Vector4, Color }
    public enum VertexElementUsage { Position, Color, TextureCoordinate }
    public class GraphicsDevice { }
    public class Texture2D : IDisposable
    {
        public bool IsDisposed { get; private set; }
        public static Action OnCreate;
        public static int Created, Disposed;
        public byte[] Pixels;
        public Texture2D(GraphicsDevice gd, int width, int height) { Created++; OnCreate?.Invoke(); }
        public static Texture2D FromStream(GraphicsDevice gd, Stream source) => new(gd, 1, 1);
        public void SetData<T>(T[] data) { }
        public void SetData(byte[] data, int offset, int length) => Pixels = data;
        public void Dispose() { Disposed++; IsDisposed = true; }
    }
}
