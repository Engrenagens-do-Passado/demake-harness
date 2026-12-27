using System;

namespace helengine.demake.play;

/// <summary>
/// One camera-visible HUD sprite. Pixels are straight-alpha RGBA8 in top-to-bottom order.
/// Upload after changing the UI and before the camera capture. The sprite and texture
/// are owned by this object. Dispose it before disposing the Core.
/// </summary>
public sealed class PlayOverlay : IDisposable
{
    readonly RenderManager2D renderer;
    readonly Entity node;
    readonly RuntimeTexture texture;
    bool disposed;
    public int Width { get; }
    public int Height { get; }

    public PlayOverlay(Core core,int width,int height,ushort layerMask=1,int left=0,int top=0)
    {
        ArgumentNullException.ThrowIfNull(core);
        if (width is <=0 or >ushort.MaxValue) throw new ArgumentOutOfRangeException(nameof(width));
        if (height is <=0 or >ushort.MaxValue) throw new ArgumentOutOfRangeException(nameof(height));
        if (layerMask==0) throw new ArgumentOutOfRangeException(nameof(layerMask));
        Width=width;
        Height=height;
        renderer=core.RenderManager2D;
        using var raw=new TextureAsset {
            Width=(ushort)width,Height=(ushort)height,ColorFormat=TextureAssetColorFormat.Rgba32,
            AlphaPrecision=TextureAssetAlphaPrecision.A8,Colors=new byte[checked(width*height*4)]
        };
        texture=renderer.BuildTextureFromRaw(raw);
        try
        {
            node=core.EntityFactory.Create("PlayOverlay");
            node.LayerMask=layerMask;
            node.InitComponents();
            node.InitChildren();
            node.LocalScale=float3.One;
            node.LocalOrientation=float4.Identity;
            node.LocalPosition=new float3(left,top,.5f);
            node.AddComponent(new SpriteComponent {Texture=texture,Size=new int2(width,height),Pivot=new float2(0,0)});
            node.InitializeHierarchy();
        }
        catch
        {
            node?.Dispose();
            renderer.ReleaseTexture(texture);
            throw;
        }
    }

    public bool Visible
    {
        get { ObjectDisposedException.ThrowIf(disposed,this); return node.Enabled; }
        set { ObjectDisposedException.ThrowIf(disposed,this); if(node.Enabled!=value)node.Enabled=value; }
    }

    public void Upload(byte[] rgba) => Upload(0,0,Width,Height,rgba);

    /// <summary>Update a tightly packed source rectangle. Coordinates are relative to the sprite.</summary>
    public void Upload(int x,int y,int width,int height,byte[] rgba)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        ArgumentNullException.ThrowIfNull(rgba);
        if(width<=0 || x<0 || x>Width-width)throw new ArgumentOutOfRangeException(nameof(width));
        if(height<=0 || y<0 || y>Height-height)throw new ArgumentOutOfRangeException(nameof(height));
        if(rgba.Length!=checked(width*height*4))throw new ArgumentException("Expected packed RGBA8 pixels.",nameof(rgba));
        renderer.UpdateTextureRegion(texture,x,y,width,height,rgba,width*4);
    }

    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        node.Dispose();
        renderer.ReleaseTexture(texture);
    }
}
