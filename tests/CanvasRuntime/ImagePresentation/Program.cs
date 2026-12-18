using System.Security.Cryptography;
using System.Text;
using GCCanvas.Patches;
using GCCanvas.Services;
using UnityEngine;
using UnityEngine.UI;

static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
static byte[] Png(int id,int width=1,int height=1)
{
    var b=new byte[40];new byte[]{137,80,78,71,13,10,26,10}.CopyTo(b,0);Encoding.ASCII.GetBytes("IHDR").CopyTo(b,12);
    System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(16,4),width);
    System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(20,4),height);BitConverter.GetBytes(id).CopyTo(b,32);return b;
}
string root=Path.Combine(Path.GetTempPath(),"gc-image-presentation-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
ImageEntry Add(string kind,string name,int id,int w=1,int h=1)
{
    byte[] raw=Png(id,w,h);string hash=Convert.ToHexString(SHA256.HashData(raw)).ToLowerInvariant();
    Directory.CreateDirectory(Path.Combine(root,"images"));File.WriteAllBytes(Path.Combine(root,"images",hash+".png"),raw);
    return new(){Kind=kind,Name=name,Width=w,Height=h,Bytes=raw.Length,Sha256=hash,File="images/"+hash+".png"};
}
ImagePayloadStore Start(params ImageEntry[] entries)
{
    ImagePatch.Clear();GCCanvas.Config.Translation.Value=true;
    var s=new ImagePayloadStore(new(){Schema="gc-images-v2",Entries=entries.ToList(),Prefetch=new()},null,null,root,Path.Combine(root,"cache"));
    ImagePatch.Initialize(root,"ko",s);return s;
}
void Frame(){Time.frameCount++;ImagePatch.Tick();}
static Texture2D Original(string name,int w=1,int h=1)=>new(w,h,TextureFormat.RGBA32,false){name=name};
try
{
    ImageEntry a=Add("texture","page-a",1),b=Add("texture","page-b",2);
    using(var store=Start(a,b))
    {
        var image=new RawImage();Texture2D sourceA=Original("page-a"),sourceB=Original("page-b");
        image.texture=sourceA;image.texture=sourceB;
        await store.GetAsync(a.Key);Frame();
        Check(image.texture!=null&&image.texture.name!="GCCanvas:"+a.Sha256,"Late page A overwrote recycled page B");
        await store.GetAsync(b.Key);Frame();Check(image.texture.name=="GCCanvas:"+b.Sha256,"Current page B not applied");
        GCCanvas.Config.Translation.Value=false;Frame();Check(image.texture==sourceB,"Disabling did not restore original");
        GCCanvas.Config.Translation.Value=true;Frame();Check(image.texture.name=="GCCanvas:"+b.Sha256,"Reenable failed");
        image.uvRect=new(0,0,0.5f,1);Frame();Check(image.texture==sourceB,"Partial UV did not keep original");
    }
    var e=Add("sprite","glyph",3,30,30);
    using(var store=Start(e))
    {
        var source=Sprite.Create(Original("source",30,30),new(0,0,30,30),new(0.2f,0.7f),77,0,SpriteMeshType.FullRect,new(1,2,3,4));source.name="glyph";
        var image=new Image{isActiveAndEnabled=false};image.sprite=source;Check(image.sprite==source,"Inactive image translated eagerly");
        await store.GetAsync(e.Key);image.isActiveAndEnabled=true;Time.frameCount++;ImagePatch.EnableImage(image);
        Check(image.sprite!=source&&image.sprite.name=="GCCanvas:glyph","Sprite route did not resolve");
        Check(image.m_OverrideSprite==null,"Translation pinned an override where game had none");
        Check(image.sprite.pivot.x==6&&image.sprite.pivot.y==21&&image.sprite.pixelsPerUnit==77&&image.sprite.border.w==4,"Sprite geometry changed");
        image.isActiveAndEnabled=false;Frame();Check(image.sprite==source&&!source.Destroyed,"Inactive cleanup destroyed source");
    }
    ImageEntry x=Add("texture","large-a",4,4096,2048),y=Add("texture","large-b",5,4096,2048),z=Add("texture","large-c",6,4096,2048);
    using(var store=Start(x,y,z))
    {
        await Task.WhenAll(store.GetAsync(x.Key),store.GetAsync(y.Key),store.GetAsync(z.Key));
        var ax=Original("large-a",4096,2048);var by=Original("large-b",4096,2048);var cz=Original("large-c",4096,2048);
        var first=new RawImage();var second=new RawImage();var third=new RawImage();
        Time.frameCount++;first.texture=ax;second.texture=by;Frame();
        Check(first.texture!=ax&&second.texture!=by,"Two large views failed");
        var kept=second.texture;Frame();third.texture=cz;Frame();
        Check(third.texture==cz&&!first.texture.Destroyed&&!kept.Destroyed,"Pinned budget destroyed active view");
        first.isActiveAndEnabled=false;Frame();
        Check(first.texture==ax&&!ax.Destroyed&&third.texture!=cz&&!kept.Destroyed,"Unused eviction failed to admit new view");
    }
    ImageEntry bad=Add("texture","bad",999),good=Add("texture","good",7);
    using(var store=Start(bad,good))
    {
        await Task.WhenAll(store.GetAsync(bad.Key),store.GetAsync(good.Key));
        var broken=new RawImage();var other=new RawImage();Time.frameCount++;
        broken.texture=Original("bad");other.texture=Original("good");Frame();Frame();
        Check(other.texture.name=="GCCanvas:"+good.Sha256,"Bad PNG starved normal image decoding");
    }
    // 1.0.7 Bug B lifecycle tests + Codex P1-1..P1-3 regression tests:
    // DontUnloadUnusedAsset, RenderTexture exclusion, P1-1 inactive eviction with unloaded original,
    // P1-2 cross-component OwnTextures copy + F2 isolation, P1-3 surgical ReloadableRawImage recovery.
    ImageEntry logo=Add("texture","gacha_logo3118",8,4096,2048),ev1=Add("texture","evict-a",9,4096,2048),ev2=Add("texture","evict-b",10,4096,2048);
    using(var store=Start(logo,ev1,ev2))
    {
        await Task.WhenAll(store.GetAsync(logo.Key),store.GetAsync(ev1.Key),store.GetAsync(ev2.Key));
        var raw=new RawImage();
        var rt=new RenderTexture(4096,2048){name="gacha_logo3118"};
        Time.frameCount++;raw.texture=rt;Frame();
        Check(raw.texture==rt,"RenderTexture must never be replaced");
        var origLogo=Original("gacha_logo3118",4096,2048);
        Time.frameCount++;raw.texture=origLogo;Frame();
        Check(raw.texture!=null&&raw.texture.name=="GCCanvas:"+logo.Sha256,"Logo did not replace");
        Check((raw.texture.hideFlags&HideFlags.DontUnloadUnusedAsset)!=0,"Decoded texture missing DontUnloadUnusedAsset");
        // P1-1: Unload native original, disable component, then apply 64 MiB cache pressure.
        // Replacement must remain pinned while raw still references it so eviction never nulls it!
        UnityEngine.Object.Destroy(origLogo);
        raw.isActiveAndEnabled=false;Frame();
        var pressure1=new RawImage();var pressure2=new RawImage();
        Time.frameCount++;pressure1.texture=Original("evict-a",4096,2048);Frame();
        Time.frameCount++;pressure2.texture=Original("evict-b",4096,2048);Frame();
        Check(raw.texture!=null&&!raw.texture.Destroyed&&raw.texture.name=="GCCanvas:"+logo.Sha256,"P1-1 regression: inactive component replacement destroyed by eviction!");
        raw.isActiveAndEnabled=true;ImagePatch.EnableTexture(raw);Frame();
        Check(raw.texture!=null&&raw.texture.name=="GCCanvas:"+logo.Sha256,"Re-enabled RawImage lost its replacement");

        // P1-3: Surgical ReloadableRawImage reset — only direct same-path enabled RawImage with null texture!
        var directLoader=new Gc.ReloadableRawImage{rawImage=new RawImage{enabled=true},currentThumbnailPath="gacha/logo/3118"};
        ImagePatch.ResetStaleThumbnailPath(directLoader,"gacha/logo/3118");
        Check(directLoader.currentThumbnailPath==null,"Same-path null-texture direct RawImage must clear stale path");
        var diffPathLoader=new Gc.ReloadableRawImage{rawImage=new RawImage{enabled=true},currentThumbnailPath="gacha/logo/3118"};
        ImagePatch.ResetStaleThumbnailPath(diffPathLoader,"gacha/logo/1198");
        Check(diffPathLoader.currentThumbnailPath=="gacha/logo/3118","Different-path transition must preserve old path for native cleanup");
        var atlasLoader=new Gc.ReloadableRawImage{rawImage=new RawImage{enabled=true},textureMaker=new Gc.CombinedTextureMaker(),currentThumbnailPath="unit/1"};
        ImagePatch.ResetStaleThumbnailPath(atlasLoader,"unit/1");
        Check(atlasLoader.currentThumbnailPath=="unit/1","CombinedTextureMaker route must never clear path");
        var pendingLoader=new Gc.ReloadableRawImage{rawImage=new RawImage{enabled=false},currentThumbnailPath="gacha/logo/3118"};
        ImagePatch.ResetStaleThumbnailPath(pendingLoader,"gacha/logo/3118");
        Check(pendingLoader.currentThumbnailPath=="gacha/logo/3118","Pending disabled RawImage load must not clear path");
    }
    // P1-2: Copy component 2's owned texture onto component 1; F2 must NEVER revert to component 1's stale original!
    ImageEntry cp1=Add("texture","copy-a",11,64,64),cp2=Add("texture","copy-b",12,64,64);
    using(var store=Start(cp1,cp2))
    {
        await Task.WhenAll(store.GetAsync(cp1.Key),store.GetAsync(cp2.Key));
        var c1=new RawImage();var c2=new RawImage();
        var orig1=Original("copy-a",64,64);var orig2=Original("copy-b",64,64);
        Time.frameCount++;c1.texture=orig1;Frame();
        Time.frameCount++;c2.texture=orig2;Frame();
        var ko2=c2.texture;
        Check(ko2!=null&&ko2.name=="GCCanvas:"+cp2.Sha256,"Component 2 did not decode copy-b");
        c1.texture=ko2;Frame();
        GCCanvas.Config.Translation.Value=false;Frame();
        Check(c1.texture!=orig1&&c1.texture==ko2,"P1-2 regression: F2 reverted copied replacement to stale original A!");
        GCCanvas.Config.Translation.Value=true;Frame();
        Check(c1.texture==ko2,"P1-2 regression: F2 back to KO did not preserve replacement B!");
    }
    Check(ImageConversion.Calls.Values.All(n=>n<=1),"More than one PNG decoded per frame");
    ImagePatch.Clear();Console.WriteLine("PASS: real presentation callbacks with adapter; recycled page safety, sprite geometry/override, disable restore, UV exclusion, pinned eviction, per-frame budget and bad-decode isolation. Native IL2CPP still requires game test.");
}
finally{ImagePatch.Clear();await Task.Delay(100);Directory.Delete(root,true);}
