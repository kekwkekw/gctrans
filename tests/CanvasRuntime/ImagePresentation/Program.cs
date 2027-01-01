using System.Security.Cryptography;
using System.Text;
using GCCanvas.Patches;
using GCCanvas.Services;
using UnityEngine;
using UnityEngine.UI;

static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
{
    var flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
    var hooks = typeof(RawTrace);
    var before = hooks.GetMethod("Before", flags);
    var after = hooks.GetMethod("After", flags);
    var target = new RawImage();
    object[] captured = { target, null, null };
    before.Invoke(null, captured);
    Check(after.Invoke(null, new[] { captured[2], null }) == null, "setter success");
    var src = new Texture2D(1,1,TextureFormat.RGBA32,false);
    var dst = new Texture2D(1,1,TextureFormat.RGBA32,false);
    object[] outer = { target, src, null }, inner = { target, dst, null };
    before.Invoke(null, outer);
    int seq = RawTrace.Current;
    before.Invoke(null, inner);
    RawTrace.Substitution(seq, target, src, dst);
    Check(RawTrace.Current != seq, "nested trace");
    after.Invoke(null, new[] { inner[2], null });
    Check(RawTrace.Current == seq, "nested return");
    RawTrace.Substitution(seq, target, src, dst);
    var history = (RawTrace.Entry[])hooks.GetField("History", flags).GetValue(null);
    var entry = history[seq & 63];
    Check(entry.To == src.GetInstanceID() && entry.Output == dst.GetInstanceID() &&
          entry.Observed && entry.Changed && !entry.Own, "input vs substitution");
    after.Invoke(null, new[] { outer[2], null });
    Check(RawTrace.Current == 0, "trace stack empty");
    var disable=hooks.GetMethod("Disabled",flags);
    var destroy=hooks.GetMethod("Leaving",flags);
    disable.Invoke(null,new object[]{target,typeof(Lifecycle).GetMethod("OnDisable")});
    destroy.Invoke(null,new object[]{target,typeof(Lifecycle).GetMethod("OnDestroy")});
    UnityEngine.Object.Destroy(target);
    try
    {
        RawTrace.Writing=true;
        before.Invoke(null,captured);
    }
    finally { RawTrace.Writing=false; }
    var ex = new InvalidOperationException("sensitive");
    var output = Console.Out;
    var writer = new StringWriter();
    try
    {
        Console.SetOut(writer);
        for (int n=0;n<10;n++)
            Check(ReferenceEquals(after.Invoke(null,new[]{captured[2],ex}),ex), "preserve setter error");
    }
    finally { Console.SetOut(output); }
    Check(writer.ToString().Split("[RawTrace]").Length==9 && !writer.ToString().Contains("sensitive"), "bounded metadata");
    Check(writer.ToString().Contains("dead=True write=True") && writer.ToString().Contains("OnDisable@") && writer.ToString().Contains("OnDestroy@"), "destroyed receiver and own-write trace");
    Console.WriteLine("PASS: RawTrace success, preservation, error cap and message isolation");
}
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
    {
        var small=Add("texture","mpb108",9801,1024,71);
        var full=Add("texture","mpb108",9802,1736,120);
        var other=Add("texture","ebs108",9803,1024,71);
        var fake=Add("texture","mpb108x",9804,1024,71);
        var mp=new RawImage();var source=Original("mpb108",1736,120);
        using(var store=Start(small,other,fake))
        {
            await store.GetAsync(small.Key);
            mp.texture=source;Frame();
            Check(mp.texture.name=="GCCanvas:"+small.Sha256,"PC mission variant");
            mp.uvRect=new(0,0,0.5f,1);Frame();Check(mp.texture==source,"Cropped banner");
            Check(TextureIdentity.Resolve(mp,source,store)==null,"Partial UV fallback");
            mp.uvRect=new(0,0,1,1);
            foreach(string name in new[]{"mpb109","ebs108","mpb108x"})
                Check(TextureIdentity.Resolve(mp,Original(name,1736,120),store)==null,"Cross-banner fallback");
            Check(TextureIdentity.Resolve(mp,Original("mpb108",1735,120),store)==null,"Unverified size");
            mp.texture=source;Frame();GCCanvas.Config.Translation.Value=false;Frame();
            Check(mp.texture==source,"Mission toggle restore");
        }
        using(var store=Start(small,full))
            Check(TextureIdentity.Resolve(mp,source,store)==full.Key,"Exact mission entry must win");
        using(var store=Start(full))
            Check(TextureIdentity.Resolve(mp,Original("mpb108",1024,71),store)==full.Key,"Mobile mission variant");
        Console.WriteLine("PASS: mission size pair, exact first, full UV, restore, unrelated IDs excluded");
    }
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
    // P1-2: Copy component 2's owned texture onto component 1; donor recovery restores orig2 (never stale orig1!) on F2 OFF.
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
        Check(c1.texture!=orig1&&c1.texture==orig2,"P1-2 regression: F2 did not restore donor orig2 (or reverted to stale orig1)!");
        Check(!orig1.Destroyed&&!orig2.Destroyed&&!ko2.Destroyed,"P1-2 regression: F2 toggle destroyed live textures");
        GCCanvas.Config.Translation.Value=true;Frame();
        Check(c1.texture==ko2,"P1-2 regression: F2 back to KO did not preserve replacement B!");

        // P1-02 (1.0.8): Donorless copy survives F2 OFF and live edition reload without turning blank,
        // and final Clear() detaches texture before destroying owned payload.
        UnityEngine.Object.Destroy(orig2);
        c2.isActiveAndEnabled=false;Frame();
        var orphan=new RawImage();
        orphan.texture=ko2;Frame();
        GCCanvas.Config.Translation.Value=false;Frame();
        Check(orphan.texture==ko2&&!ko2.Destroyed,"Donorless copy was dropped or destroyed on F2 OFF");
        GCCanvas.Config.Translation.Value=true;Frame();
        var store2=new ImagePayloadStore(new(){Schema="gc-images-v2",Entries=new(){cp1,cp2},Prefetch=new()},null,null,root,Path.Combine(root,"cache"));
        ImagePatch.Initialize(root,"ko",store2);
        Check(orphan.texture==ko2&&!ko2.Destroyed,"Edition reload blanked or destroyed live donorless replacement");

        // P1-02 (1.0.8): 2048 binding-capacity boundary must never leave an untracked component referencing an owned texture.
        var fillers=new List<RawImage>(2050);
        for(int i=0;i<2049;i++)
        {
            var r=new RawImage();
            r.texture=Original("copy-a",64,64);
            fillers.Add(r);
        }
        var overflow=new RawImage();
        overflow.texture=ko2;
        ImagePatch.Clear();
        Check(orphan.texture==null,"Final Clear() did not detach orphaned replacement before destroying it");
        Check(overflow.texture==null||!overflow.texture.Destroyed,"Capacity overflow component kept destroyed owned texture after Clear()");
        store2.Dispose();
    }
    // P1-02 (1.0.8): Shared-PNG donor ambiguity, failed-restore pin retention, and nested setter callback during Clear().
    {
        byte[] sharedRaw=Png(77,64,64);
        string sharedHash=Convert.ToHexString(SHA256.HashData(sharedRaw)).ToLowerInvariant();
        Directory.CreateDirectory(Path.Combine(root,"images"));
        File.WriteAllBytes(Path.Combine(root,"images",sharedHash+".png"),sharedRaw);
        ImageEntry s1=new(){Kind="texture",Name="shared-ev-a",Width=64,Height=64,Bytes=sharedRaw.Length,Sha256=sharedHash,File="images/"+sharedHash+".png"};
        ImageEntry s2=new(){Kind="texture",Name="shared-ev-b",Width=64,Height=64,Bytes=sharedRaw.Length,Sha256=sharedHash,File="images/"+sharedHash+".png"};
        using var store=Start(s1,s2);
        await Task.WhenAll(store.GetAsync(s1.Key),store.GetAsync(s2.Key));
        var origA=Original("shared-ev-a",64,64);var origB=Original("shared-ev-b",64,64);
        var imgA=new RawImage();var imgB=new RawImage();
        Time.frameCount++;imgA.texture=origA;imgB.texture=origB;Frame();
        Check(imgA.texture==imgB.texture&&imgA.texture.name=="GCCanvas:"+sharedHash,"Shared PNG did not deduplicate");
        var sharedKo=imgB.texture;
        UnityEngine.Object.Destroy(origB);
        var copyB=new RawImage();
        copyB.texture=sharedKo;
        GCCanvas.Config.Translation.Value=false;Frame();
        Check(!ReferenceEquals(copyB.texture,origA)&&copyB.texture==sharedKo&&!sharedKo.Destroyed,
            "P1-02 shared-PNG ambiguity: F2 restored wrong event A onto copy of B!");
        GCCanvas.Config.Translation.Value=true;Frame();
        // Failed restore must retain lease so Clear() does not destroy a texture still held by a live component.
        copyB.ThrowOnTextureSet=true;
        // Nested setter callback during Clear() assigning an owned texture to a sibling OR back to itself
        // must never leave a destroyed owned texture attached (use ReferenceEquals, not overloaded Unity == null!).
        var nestedSibling=new RawImage();
        bool selfReassigned=false;
        imgA.OnTextureSet=_=>
        {
            nestedSibling.texture=sharedKo;
            if(!selfReassigned){selfReassigned=true;imgA.texture=sharedKo;}
        };
        ImagePatch.Clear();
        Check(ReferenceEquals(copyB.texture,sharedKo)&&!sharedKo.Destroyed,"Failed restore destroyed texture still attached to live component!");
        Check(ReferenceEquals(nestedSibling.texture,null),"Nested sibling callback during Clear() left owned texture attached!");
        Check(ReferenceEquals(imgA.texture,null)||!imgA.texture.Destroyed,"Same-component callback during Clear() left destroyed owned texture!");
        copyB.ThrowOnTextureSet=false;
        imgA.OnTextureSet=null;
        ImagePatch.Clear();
        Check(ReferenceEquals(copyB.texture,null)&&sharedKo.Destroyed,"Subsequent clean Clear() did not detach and release remaining payload");

        // P1-02 (1.0.8 Round 3): Unhooked shutdown simulation (Harmony already removed before ImagePatch.Clear()).
        using var storeUnhooked=Start(s1,s2);
        await Task.WhenAll(storeUnhooked.GetAsync(s1.Key),storeUnhooked.GetAsync(s2.Key));
        var origU1=Original("shared-ev-a",64,64);var origU2=Original("shared-ev-b",64,64);
        var uA=new RawImage();var uB=new RawImage();
        Time.frameCount++;uA.texture=origU1;uB.texture=origU2;Frame();
        var koU=uA.texture;
        Check(koU!=null&&koU.name=="GCCanvas:"+sharedHash,"Unhooked test did not decode shared payload");
        var unhookedSibling=new RawImage { isActiveAndEnabled=false };
        bool firedUnhooked=false;
        uA.OnTextureSet=_=>
        {
            if(firedUnhooked)return;
            firedUnhooked=true;
            unhookedSibling.texture=koU;
            uA.texture=koU;
        };
        RawImage.HooksEnabled=false;
        try { ImagePatch.Clear(); }
        finally { RawImage.HooksEnabled=true; uA.OnTextureSet=null; }
        Check(ReferenceEquals(unhookedSibling.texture,null),"Unhooked inactive sibling kept owned texture after Clear()!");
        Check(ReferenceEquals(uA.texture,null),"Unhooked self-reassigned component kept owned texture after Clear()!");
        Check(koU.Destroyed,"Cleanly detached unhooked shared payload was not destroyed");

        // P1-02a (1.0.8 Round 4): Reentrant reassignment during F2 OFF from payload A to shared payload B/C
        // must preserve B/C's new lease through Restore()'s finally block, surviving budget eviction and edition reload.
        var extraEntries=new List<ImageEntry>{s1,s2};
        byte[] aRaw=Png(91,64,64);
        string aHash=Convert.ToHexString(SHA256.HashData(aRaw)).ToLowerInvariant();
        File.WriteAllBytes(Path.Combine(root,"images",aHash+".png"),aRaw);
        ImageEntry eA=new(){Kind="texture",Name="reentrant-a",Width=64,Height=64,Bytes=aRaw.Length,Sha256=aHash,File="images/"+aHash+".png"};
        extraEntries.Add(eA);
        for(int p=0;p<16;p++)
        {
            byte[] pageRaw=Png(100+p,1460,736);
            string pageHash=Convert.ToHexString(SHA256.HashData(pageRaw)).ToLowerInvariant();
            File.WriteAllBytes(Path.Combine(root,"images",pageHash+".png"),pageRaw);
            extraEntries.Add(new(){Kind="texture",Name="evict-page-"+p,Width=1460,Height=736,Bytes=pageRaw.Length,Sha256=pageHash,File="images/"+pageHash+".png"});
        }
        using var storeR4=Start(extraEntries.ToArray());
        await Task.WhenAll(extraEntries.Select(e=>storeR4.GetAsync(e.Key)));
        var rA=new RawImage();var rB=new RawImage();var rC=new RawImage();
        var oA=Original("reentrant-a",64,64);var oB=Original("shared-ev-a",64,64);var oC=Original("shared-ev-b",64,64);
        Time.frameCount++;rA.texture=oA;Frame();
        Time.frameCount++;rB.texture=oB;rC.texture=oC;Frame();
        var sharedR4=rB.texture as Texture2D;
        Check(sharedR4!=null&&sharedR4.name=="GCCanvas:"+sharedHash,"Round 4 shared payload did not decode");
        bool reassignedR4=false;
        rA.OnTextureSet=_=>{ if(!reassignedR4){reassignedR4=true;rA.texture=sharedR4;} };
        GCCanvas.Config.Translation.Value=false;Frame();
        rA.OnTextureSet=null;
        rA.isActiveAndEnabled=false;rB.isActiveAndEnabled=false;rC.isActiveAndEnabled=false;Frame();
        GCCanvas.Config.Translation.Value=true;Frame();
        for(int p=0;p<16;p++)
        {
            Time.frameCount++;
            var pageImg=new RawImage();
            pageImg.texture=Original("evict-page-"+p,1460,736);
            Frame();
            pageImg.isActiveAndEnabled=false;Frame();
        }
        Check(ReferenceEquals(rA.texture,sharedR4)&&!sharedR4.Destroyed,
            "P1-02a regression: reentrant lease was lost during Restore() and shared payload was destroyed under eviction!");

        // P1-02b (1.0.8 Round 4): Game-owned Sprite backed by an owned replacement Texture2D on an inactive Image
        // must prevent Clear() from destroying sprite.texture.
        var gameOwnedSprite=Sprite.Create(sharedR4,new Rect(0,0,64,64),new Vector2(0.5f,0.5f),100,0,SpriteMeshType.FullRect,default);
        var inactiveImg=new Image { isActiveAndEnabled=false };
        inactiveImg.sprite=gameOwnedSprite;
        ImagePatch.Clear();
        Check(!sharedR4.Destroyed&&!gameOwnedSprite.Destroyed&&ReferenceEquals(inactiveImg.sprite.texture,sharedR4),
            "P1-02b regression: Clear() destroyed owned Texture2D still referenced by a live game-owned Sprite!");
        inactiveImg.sprite=null;
        UnityEngine.Object.Destroy(gameOwnedSprite);
        ImagePatch.Clear();
        Check(sharedR4.Destroyed,"Once game-owned Sprite was released/destroyed, Clear() did not clean up owned Texture2D");

        // Pre-existing 2048-sprite cache boundary fix: enabling an Image with fresh mapped base AND override
        // sprites when 2048 unpinned sprites fill the cache must lease base before translating override.
        ImageEntry spEntry=new(){Kind="sprite",Name="sp-cap",Width=64,Height=64,Bytes=sharedRaw.Length,Sha256=sharedHash,File="images/"+sharedHash+".png"};
        using var storeCap=Start(spEntry);
        await storeCap.GetAsync(spEntry.Key);
        var fillerImg=new Image();
        for(int i=0;i<2048;i++)
        {
            Time.frameCount++;
            var origSp=Sprite.Create(Original("sp-cap",64,64),new Rect(0,0,64,64),new Vector2(0.5f,0.5f),100,0,SpriteMeshType.FullRect,default);
            origSp.name="sp-cap";
            fillerImg.sprite=origSp;
            if(i==0) Frame();
        }
        fillerImg.isActiveAndEnabled=false;Frame();
        var dualImg=new Image { isActiveAndEnabled=false };
        var freshBase=Sprite.Create(Original("sp-cap",64,64),new Rect(0,0,64,64),new Vector2(0.5f,0.5f),100,0,SpriteMeshType.FullRect,default);
        freshBase.name="sp-cap";
        var freshOver=Sprite.Create(Original("sp-cap",64,64),new Rect(0,0,64,64),new Vector2(0.5f,0.5f),100,0,SpriteMeshType.FullRect,default);
        freshOver.name="sp-cap";
        dualImg.sprite=freshBase;dualImg.overrideSprite=freshOver;
        dualImg.isActiveAndEnabled=true;
        ImagePatch.EnableImage(dualImg);
        Check(!ReferenceEquals(dualImg.sprite,null)&&!dualImg.sprite.Destroyed&&dualImg.sprite.name=="GCCanvas:sp-cap",
            "2048-sprite eviction destroyed freshly translated base sprite before lease!");
        Check(!ReferenceEquals(dualImg.m_OverrideSprite,null)&&!dualImg.m_OverrideSprite.Destroyed&&dualImg.m_OverrideSprite.name=="GCCanvas:sp-cap",
            "2048-sprite eviction failed to translate override sprite!");
        dualImg.overrideSprite=null;
        Check(!ReferenceEquals(dualImg.sprite,null)&&!dualImg.sprite.Destroyed,"Clearing override exposed destroyed/null base sprite!");
        ImagePatch.Clear();

        // 1.0.9 P0 IL2CPP regression: Harmony IL2CPP marshals native UnityEngine.Object pointers into
        // fresh managed wrappers per call (different CLR ReferenceEquals, identical negative GetInstanceID()).
        // Use independent payload hashes and run an initial Frame() first so both Apply() paths are genuinely deferred,
        // and verify reentrant self-assignment, sibling copy, and EnableTexture() preserve the original donor through F2 OFF and Clear().
        byte[] il2RawBytes=Png(211,64,64);
        string il2RawHash=Convert.ToHexString(SHA256.HashData(il2RawBytes)).ToLowerInvariant();
        File.WriteAllBytes(Path.Combine(root,"images",il2RawHash+".png"),il2RawBytes);
        byte[] il2SpBytes=Png(212,64,64);
        string il2SpHash=Convert.ToHexString(SHA256.HashData(il2SpBytes)).ToLowerInvariant();
        File.WriteAllBytes(Path.Combine(root,"images",il2SpHash+".png"),il2SpBytes);
        byte[] il2SelfBytes=Png(213,64,64);
        string il2SelfHash=Convert.ToHexString(SHA256.HashData(il2SelfBytes)).ToLowerInvariant();
        File.WriteAllBytes(Path.Combine(root,"images",il2SelfHash+".png"),il2SelfBytes);
        byte[] il2SibBytes=Png(214,64,64);
        string il2SibHash=Convert.ToHexString(SHA256.HashData(il2SibBytes)).ToLowerInvariant();
        File.WriteAllBytes(Path.Combine(root,"images",il2SibHash+".png"),il2SibBytes);
        byte[] il2EnBytes=Png(215,64,64);
        string il2EnHash=Convert.ToHexString(SHA256.HashData(il2EnBytes)).ToLowerInvariant();
        File.WriteAllBytes(Path.Combine(root,"images",il2EnHash+".png"),il2EnBytes);

        ImageEntry il2Tex=new(){Kind="texture",Name="evb-il2cpp",Width=64,Height=64,Bytes=il2RawBytes.Length,Sha256=il2RawHash,File="images/"+il2RawHash+".png"};
        ImageEntry il2Sp=new(){Kind="sprite",Name="sp-il2cpp",Width=64,Height=64,Bytes=il2SpBytes.Length,Sha256=il2SpHash,File="images/"+il2SpHash+".png"};
        ImageEntry il2Self=new(){Kind="texture",Name="evb-il2cpp-self",Width=64,Height=64,Bytes=il2SelfBytes.Length,Sha256=il2SelfHash,File="images/"+il2SelfHash+".png"};
        ImageEntry il2Sib=new(){Kind="texture",Name="evb-il2cpp-sib",Width=64,Height=64,Bytes=il2SibBytes.Length,Sha256=il2SibHash,File="images/"+il2SibHash+".png"};
        ImageEntry il2En=new(){Kind="texture",Name="evb-il2cpp-en",Width=64,Height=64,Bytes=il2EnBytes.Length,Sha256=il2EnHash,File="images/"+il2EnHash+".png"};
        using var storeIl2=Start(il2Tex,il2Sp,il2Self,il2Sib,il2En);
        UnityEngine.Object.UseNegativeIds=true;
        RawImage.SimulateIl2CppMarshaling=true;
        Image.SimulateIl2CppMarshaling=true;
        try
        {
            // Complete startup RebindActiveGraphics() tick BEFORE creating deferred test graphics!
            Time.frameCount++;Frame();

            // (a) Genuinely deferred RawImage Apply() with fresh IL2CPP wrappers + negative InstanceIDs.
            var il2Raw=new RawImage();
            var origIl2Tex=Original("evb-il2cpp",64,64);
            Check(origIl2Tex.GetInstanceID()<0,"Expected negative runtime InstanceID");
            il2Raw.texture=origIl2Tex;
            Check(il2Raw.texture==origIl2Tex,"Expected deferred RawImage replacement before download completes");
            await storeIl2.GetAsync(il2Tex.Key);
            Time.frameCount++;Frame();
            Check(il2Raw.texture!=null&&il2Raw.texture.name=="GCCanvas:"+il2RawHash,
                "1.0.9 IL2CPP marshaling broke genuinely deferred RawImage Apply()!");
            var koIl2Tex=il2Raw.texture;
            GCCanvas.Config.Translation.Value=false;Frame();
            Check(il2Raw.texture==origIl2Tex,"1.0.9 IL2CPP marshaling broke F2 OFF RawImage restore!");
            GCCanvas.Config.Translation.Value=true;Frame();
            Check(il2Raw.texture==koIl2Tex,"1.0.9 IL2CPP marshaling broke F2 ON RawImage re-apply!");

            // (b) Genuinely deferred Image Apply() with independent payload hash.
            var il2Img=new Image();
            var origIl2Sp=Sprite.Create(Original("sp-il2cpp",64,64),new Rect(0,0,64,64),new Vector2(0.5f,0.5f),100,0,SpriteMeshType.FullRect,default);
            origIl2Sp.name="sp-il2cpp";
            il2Img.sprite=origIl2Sp;
            Check(il2Img.sprite==origIl2Sp,"Expected deferred Image replacement before download completes");
            await storeIl2.GetAsync(il2Sp.Key);
            Time.frameCount++;Frame();
            Check(il2Img.sprite!=null&&il2Img.sprite.name=="GCCanvas:sp-il2cpp",
                "1.0.9 IL2CPP marshaling broke genuinely deferred Image Apply()!");
            GCCanvas.Config.Translation.Value=false;Frame();
            Check(il2Img.sprite==origIl2Sp,"1.0.9 IL2CPP marshaling broke F2 OFF Image restore!");
            GCCanvas.Config.Translation.Value=true;Frame();
            Check(il2Img.sprite!=null&&il2Img.sprite.name=="GCCanvas:sp-il2cpp","1.0.9 IL2CPP marshaling broke F2 ON Image re-apply!");

            // (c) Reentrant self-assignment during deferred Apply(): raw.texture = raw.texture.
            var rSelf=new RawImage();
            var oSelf=Original("evb-il2cpp-self",64,64);
            rSelf.texture=oSelf;
            Check(rSelf.texture==oSelf,"Expected deferred self-reentrant replacement");
            bool selfCb=false;
            rSelf.OnTextureSet=_=>{ if(!selfCb){selfCb=true;rSelf.texture=rSelf.texture;} };
            await storeIl2.GetAsync(il2Self.Key);
            Time.frameCount++;Frame();
            rSelf.OnTextureSet=null;
            Check(rSelf.texture!=null&&rSelf.texture.name=="GCCanvas:"+il2SelfHash,"Self-reentrant Apply() failed");

            // (d) Reentrant sibling copy during deferred Apply(): sibling.texture = raw.texture.
            var rSibSrc=new RawImage();
            var rSibDst=new RawImage();
            var oSib=Original("evb-il2cpp-sib",64,64);
            rSibSrc.texture=oSib;
            bool sibCb=false;
            rSibSrc.OnTextureSet=_=>{ if(!sibCb){sibCb=true;rSibDst.texture=rSibSrc.texture;} };
            await storeIl2.GetAsync(il2Sib.Key);
            Time.frameCount++;Frame();
            rSibSrc.OnTextureSet=null;
            Check(rSibDst.texture!=null&&rSibDst.texture.name=="GCCanvas:"+il2SibHash,"Sibling-copy Apply() failed");

            // (e) Reentrant EnableTexture() during deferred Apply().
            var rEn=new RawImage();
            var oEn=Original("evb-il2cpp-en",64,64);
            rEn.texture=oEn;
            bool enCb=false;
            rEn.OnTextureSet=_=>{ if(!enCb){enCb=true;ImagePatch.EnableTexture(rEn);} };
            await storeIl2.GetAsync(il2En.Key);
            Time.frameCount++;Frame();
            rEn.OnTextureSet=null;
            Check(rEn.texture!=null&&rEn.texture.name=="GCCanvas:"+il2EnHash,"EnableTexture-reentrant Apply() failed");

            // F2 OFF and Clear() must restore EVERY reentrant target to its original texture (NEVER null!).
            GCCanvas.Config.Translation.Value=false;Frame();
            Check(rSelf.texture==oSelf,"Reentrant self-assignment lost original on F2 OFF!");
            Check(rSibSrc.texture==oSib&&rSibDst.texture==oSib,"Reentrant sibling copy lost original on F2 OFF!");
            Check(rEn.texture==oEn,"Reentrant EnableTexture lost original on F2 OFF!");
            GCCanvas.Config.Translation.Value=true;Frame();
            ImagePatch.Clear();
            Check(il2Raw.texture==origIl2Tex&&il2Img.sprite==origIl2Sp,"1.0.9 IL2CPP marshaling broke Clear() restore!");
            Check(rSelf.texture==oSelf,"Reentrant self-assignment became null on Clear()!");
            Check(rSibSrc.texture==oSib&&rSibDst.texture==oSib,"Reentrant sibling copy became null on Clear()!");
            Check(rEn.texture==oEn,"Reentrant EnableTexture became null on Clear()!");
        }
        finally
        {
            UnityEngine.Object.UseNegativeIds=false;
            RawImage.SimulateIl2CppMarshaling=false;
            Image.SimulateIl2CppMarshaling=false;
        }
    }
    var newsA = Add("texture","apl31166",805,1380,800);
    var newsB = Add("texture","apl31165",806,1380,800);
    using (var store = Start(newsA,newsB))
    {
        var raw = new RawImage();
        var first = Original("",1380,800);
        var second = Original("",1380,800);
        var popup = raw.Popup = new Gc.NewsPopup {
            _newsImage = raw,
            _imagePaths = new[] { "https://example.invalid/secure/img/information/apl31166.png?x=1#/other", "apl31165.png" },
            _listTexture = new() { first, second }
        };
        var named = Original("apl31165",1380,800);
        Check(TextureIdentity.Resolve(new RawImage(),named,store)==null,"Notice name outside popup");
        popup._listTexture[0]=named;
        Check(TextureIdentity.Resolve(raw,named,store)==null,"Notice name conflicts with current path");
        popup._listTexture[0]=first;
        popup._listTexture[1]=named;
        popup._textureIndex=1;
        Check(TextureIdentity.Resolve(raw,named,store)==newsB.Key,"Named notice in correct slot");
        popup._textureIndex=0;
        popup._listTexture[1]=second;
        Check(TextureIdentity.Resolve(new RawImage { Popup=popup }, first, store)==null,"Sibling popup slot");
        Check(TextureIdentity.Resolve(new RawImage(), first, store)==null,"Unrelated unnamed image");
        Check(TextureIdentity.Resolve(raw, second, store)==null,"Mismatched source");
        Check(TextureIdentity.Resolve(raw, first.CloneWrapper(), store)==newsA.Key,"Native wrapper identity");
        Check(TextureIdentity.NoticeName("apl.png")==null && TextureIdentity.NoticeName("apl1.jpg")==null &&
              TextureIdentity.NoticeName("bad?src=/apl31166.png")==null && TextureIdentity.NoticeName("apl4x.png")==null,
              "Malformed path must not claim a notice");
        popup._textureIndex=-1;
        Check(TextureIdentity.Resolve(raw, first, store)==null,"Negative page");
        popup._textureIndex=2;
        Check(TextureIdentity.Resolve(raw, first, store)==null,"Page overrun");
        popup._textureIndex=0;
        popup._listTexture.RemoveAt(1);
        Check(TextureIdentity.Resolve(raw, first, store)==null,"Partial or failed download");
        popup._listTexture.Add(second);
        popup._listTexture[0]=Original("",1380,799);
        Check(TextureIdentity.Resolve(raw, popup._listTexture[0], store)==null,"Wrong dimensions");
        popup._listTexture[0]=first;
        raw.texture=first;
        popup._textureIndex=1;
        raw.texture=second;
        await store.GetAsync(newsA.Key); Frame();
        Check(raw.texture.name!="GCCanvas:"+newsA.Sha256,"Late news page A");
        await store.GetAsync(newsB.Key); Frame();
        Check(raw.texture.name=="GCCanvas:"+newsB.Sha256,"News page B");
        var copied = new RawImage();
        var otherSlot = new RawImage { Popup=popup };
        copied.texture=raw.texture; otherSlot.texture=raw.texture; Frame();
        bool isolated=copied.texture==second && otherSlot.texture==second;
        var active=raw.texture;
        popup._newsImage=otherSlot;
        raw.ThrowOnTextureSet=true; Frame();
        Check(raw.texture==active,"Failed restore lost live texture");
        raw.ThrowOnTextureSet=false; Frame();
        bool retried=raw.texture==second;
        popup._newsImage=raw; raw.texture=second; Frame();
        popup._imagePaths[1]="apl31166.png"; Frame(); Frame(); Frame();
        bool noWrongNotice=raw.texture==second;
        Console.WriteLine($"Notice scope isolation={isolated} restoreRetry={retried} pathSwapSafe={noWrongNotice}");
        Check(isolated && retried && noWrongNotice,"Notice metadata and ownership invalidation");
        GCCanvas.Config.Translation.Value=false; Frame();
        GCCanvas.Config.Translation.Value=true; Frame(); Frame();
        Check(raw.texture==second,"Path swap during language rebind");
        popup._textureIndex=0; raw.texture=first; Frame();
        popup._textureIndex=1; raw.texture=second; Frame();
        Check(raw.texture==second,"Path swap during page revisit");
        popup._imagePaths[1]="apl31165.png"; Frame();
        Check(raw.texture.name=="GCCanvas:"+newsB.Sha256,"Recovery after path swap");
        popup._imagePaths[1]="apl31166.png"; Frame();
        var newer=Original("",1380,800);
        popup._listTexture[1]=newer;
        raw.texture=newer; Frame();
        Check(raw.texture.name=="GCCanvas:"+newsA.Sha256,"New notice source not recognized");
        popup._listTexture[1]=second;
        popup._imagePaths[1]="apl31165.png"; raw.texture=second; Frame();
        popup._imagePaths[1]="apl99999.png"; Frame();
        Check(raw.texture==second,"Stale notice after metadata-only invalidation");
        popup._imagePaths[1]="apl31165.png"; Frame();
        Check(raw.texture.name=="GCCanvas:"+newsB.Sha256,"Path recovery without setter");
        popup._textureIndex=0; Frame();
        Check(raw.texture==second,"Index changed before native texture");
        popup._listTexture.RemoveAt(1);
        raw.texture=first; Frame();
        Check(raw.texture==first,"Partial list replaced");
        popup._listTexture.Add(second); Frame();
        Check(raw.texture.name=="GCCanvas:"+newsA.Sha256,"Partial list completed without setter");
        popup._textureIndex=1; raw.texture=second; Frame();
        GCCanvas.Config.Translation.Value=false; Frame();
        Check(raw.texture==second && second.name=="","News original not restored");
        popup._textureIndex=0;
        raw.texture=first;
        GCCanvas.Config.Translation.Value=true; Frame();Frame();
        Check(raw.texture.name=="GCCanvas:"+newsA.Sha256,"Rebind after page change in Japanese");
        popup._imagePaths[0]="apl99999.png"; raw.texture=first; Frame();
        Check(raw.texture==first,"Unregistered popup must stay original");
        var unknown=Original("",1380,800);
        popup._listTexture[0]=unknown; raw.texture=unknown; Frame();
        Check(raw.texture==unknown,"New unregistered notice");
        popup._imagePaths[0]="apl31166.png"; Frame(); Frame();
        Check(raw.texture==unknown,"Unregistered original changed by metadata only");
        GCCanvas.Config.Translation.Value=false; Frame();
        GCCanvas.Config.Translation.Value=true; Frame(); Frame();
        Check(raw.texture==unknown,"Unregistered original changed after toggle");
        using var refreshed=new ImagePayloadStore(new(){Schema="gc-images-v2",Entries=new(){newsA,newsB},Prefetch=new()},null,null,root,Path.Combine(root,"cache"));
        ImagePatch.Initialize(root,"ko",refreshed);
        await refreshed.GetAsync(newsA.Key); Frame(); Frame();
        Check(raw.texture==unknown,"News identity lost when replacing the store");
        popup._listTexture[0]=first; raw.texture=first; Frame();
        Check(raw.texture.name=="GCCanvas:"+newsA.Sha256,"Registered source recovery");
        ImagePatch.Clear();
        Console.WriteLine("PASS: NewsPopup identity, collisions, missing data, paging, deferred loads and language rebind.");
    }
    Check(ImageConversion.Calls.Values.All(n=>n<=1),"More than one PNG decoded per frame");
    ImagePatch.Clear();Console.WriteLine("PASS: real presentation callbacks with adapter; recycled page safety, sprite geometry/override, disable restore, UV exclusion, pinned eviction, per-frame budget and bad-decode isolation. Native IL2CPP still requires game test.");
}
finally{ImagePatch.Clear();await Task.Delay(100);Directory.Delete(root,true);}
internal static class Lifecycle { public static void OnDisable() {} public static void OnDestroy() {} }
