global using Logger = GCCanvas.Services.Logger;
// Small presentation adapter: tests actual callback logic, not native IL2CPP/Harmony.
namespace HarmonyLib
{
    public enum MethodType{Setter}
    [System.AttributeUsage(System.AttributeTargets.Class|System.AttributeTargets.Method,AllowMultiple=true)]
    public sealed class HarmonyPatch:System.Attribute{public HarmonyPatch(){}public HarmonyPatch(System.Type t,string name){}public HarmonyPatch(System.Type t,string name,MethodType m){}}
    public sealed class HarmonyPriority:System.Attribute { public HarmonyPriority(int priority){} }
    public static class Priority { public const int First=800; }
    public sealed class HarmonyFinalizer:System.Attribute {}
    public sealed class HarmonyPrefix:System.Attribute{}
    public sealed class HarmonyPostfix:System.Attribute{}
}
namespace UnityEngine
{
    [System.Flags] public enum HideFlags { None = 0, DontUnloadUnusedAsset = 32 }
    public class Object
    {
        private static int next;private readonly int id;
        public static bool UseNegativeIds = false;
        private static int NextId()
        {
            int n = System.Threading.Interlocked.Increment(ref next);
            return UseNegativeIds ? -n : n;
        }
        public bool Destroyed;public string name="";public HideFlags hideFlags;
        public System.IntPtr Pointer=>new(id);
        public int GetInstanceID()=>id;
        public T TryCast<T>() where T:class=>this as T;
        public static void Destroy(Object value){if(value is not null)value.Destroyed=true;}
        public static void DontDestroyOnLoad(Object value){}
        private static readonly List<Object> Objects = new();
        public Object() { id=NextId(); Objects.Add(this); }
        protected Object(int existingId, bool track = false) { id=existingId; if (track) Objects.Add(this); }
        public static T[] FindObjectsOfType<T>() where T:Object => Objects.OfType<T>().Where(x=>!x.Destroyed).ToArray();
        public static T[] FindObjectsOfType<T>(bool includeInactive) where T:Object => Objects.OfType<T>().Where(x=>!x.Destroyed&&(includeInactive||x is not UnityEngine.UI.Graphic g||g.isActiveAndEnabled)).ToArray();
        public static bool operator ==(Object a,Object b)
        {
            bool an=a is null||a.Destroyed,bn=b is null||b.Destroyed;
            return an&&bn||!an&&!bn&&a.id==b.id;
        }
        public static bool operator !=(Object a,Object b)=>!(a==b);
        public override bool Equals(object other)=>this==other as Object;
        public override int GetHashCode()=>id;
    }
    public struct Rect(float x,float y,float width,float height)
    {
        public float x=x,y=y,width=width,height=height;
        public static bool operator ==(Rect a,Rect b)=>a.x==b.x&&a.y==b.y&&a.width==b.width&&a.height==b.height;
        public static bool operator !=(Rect a,Rect b)=>!(a==b);
        public override bool Equals(object x)=>x is Rect r&&this==r;
        public override int GetHashCode()=>System.HashCode.Combine(x,y,width,height);
    }
    public struct Vector2(float x,float y){public float x=x,y=y;}
    public struct Vector4(float x,float y,float z,float w){public float x=x,y=y,z=z,w=w;}
    public enum TextureFormat{RGBA32}public enum FilterMode{Bilinear}public enum TextureWrapMode{Clamp}public enum SpriteMeshType{FullRect}
    public class Texture:Object
    {
        public int width,height;
        public Texture(){}
        protected Texture(int existingId):base(existingId){}
    }
    public sealed class RenderTexture:Texture{public RenderTexture(int w,int h){width=w;height=h;}}
    public sealed class Texture2D:Texture
    {
        public FilterMode filterMode;public TextureWrapMode wrapMode;
        public Texture2D(int w,int h,TextureFormat f,bool m){width=w;height=h;}
        private Texture2D(Texture2D src):base(src.GetInstanceID()){name=src.name;width=src.width;height=src.height;filterMode=src.filterMode;wrapMode=src.wrapMode;hideFlags=src.hideFlags;Destroyed=src.Destroyed;}
        internal Texture2D CloneWrapper()=>new(this);
    }
    public sealed class Sprite:Object
    {
        public Rect rect;public Vector2 pivot;public Vector4 border;public float pixelsPerUnit;public Texture2D texture;
        public Sprite(){}
        private Sprite(Sprite src):base(src.GetInstanceID()){name=src.name;rect=src.rect;pivot=src.pivot;border=src.border;pixelsPerUnit=src.pixelsPerUnit;texture=src.texture;hideFlags=src.hideFlags;Destroyed=src.Destroyed;}
        internal Sprite CloneWrapper()=>new(this);
        public static Sprite Create(Texture2D t,Rect r,Vector2 p,float ppu,uint e,SpriteMeshType mesh,Vector4 b)=>
            new(){texture=t,rect=r,pivot=new(p.x*r.width,p.y*r.height),pixelsPerUnit=ppu,border=b};
    }
    public static class Time{public static int frameCount;}
    public static class ImageConversion
    {
        public static readonly Dictionary<int,int> Calls=new();
        public static bool LoadImage(Texture2D t,byte[] b,bool unreadable)
        {
            Calls.TryGetValue(Time.frameCount,out int n);Calls[Time.frameCount]=n+1;
            if(BitConverter.ToInt32(b,32)==999)return false;
            t.width=System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(16,4));
            t.height=System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(20,4));return true;
        }
    }
}
namespace UnityEngine.UI
{
    public class Graphic:UnityEngine.Object{public bool isActiveAndEnabled=true;public bool enabled=true;}
    public class MaskableGraphic:Graphic{}
    public class Image:MaskableGraphic
    {
        private UnityEngine.Sprite _sprite;public UnityEngine.Sprite m_OverrideSprite;
        public static bool HooksEnabled=true;
        public static bool SimulateIl2CppMarshaling=false;
        private static UnityEngine.Sprite Marshal(UnityEngine.Sprite s)=>SimulateIl2CppMarshaling&&s is not null?s.CloneWrapper():s;
        public UnityEngine.Sprite sprite{get=>_sprite;set{var v=Marshal(value);if(HooksEnabled)GCCanvas.Patches.ImagePatch.SetSprite(this,ref v);_sprite=v==value?value:v;}}
        public UnityEngine.Sprite overrideSprite{get=>m_OverrideSprite;set{var v=Marshal(value);if(HooksEnabled)GCCanvas.Patches.ImagePatch.SetOverride(this,ref v);m_OverrideSprite=v==value?value:v;}}
    }
    public class RawImage:MaskableGraphic
    {
        public Gc.NewsPopup Popup;
        public T GetComponentInParent<T>() where T:class => Popup as T;
        private UnityEngine.Texture _texture;public UnityEngine.Rect uvRect=new(0,0,1,1);
        public System.Action<UnityEngine.Texture> OnTextureSet;
        public bool ThrowOnTextureSet;
        public static bool HooksEnabled=true;
        public static bool SimulateIl2CppMarshaling=false;
        private static UnityEngine.Texture Marshal(UnityEngine.Texture t)=>SimulateIl2CppMarshaling&&t is UnityEngine.Texture2D t2?t2.CloneWrapper():t;
        public UnityEngine.Texture texture
        {
            get=>_texture;
            set
            {
                if(ThrowOnTextureSet)throw new System.InvalidOperationException("injected restore failure");
                var v=Marshal(value);if(HooksEnabled)GCCanvas.Patches.ImagePatch.SetTexture(this,ref v);_texture=v==value?value:v;
                OnTextureSet?.Invoke(_texture);
            }
        }
    }
}
namespace Gc
{
    public sealed class NewsPopup:UnityEngine.Object
    {
        public UnityEngine.UI.RawImage _newsImage;
        public string[] _imagePaths;
        public List<UnityEngine.Texture> _listTexture;
        public int _textureIndex;
    }
    public sealed class CombinedTextureMaker { }
    public sealed class ReloadableRawImage
    {
        public UnityEngine.UI.RawImage rawImage;
        public CombinedTextureMaker textureMaker;
        public string currentThumbnailPath;
        public void SetTexture(string path, bool isSingleAB)
        {
            GCCanvas.Patches.ImagePatch.ResetStaleThumbnailPath(this, path);
            if (currentThumbnailPath == path) return;
            currentThumbnailPath = path;
        }
    }
}
namespace GCCanvas
{
    public static class Config{public static class Translation{public static bool Value=true;}}
    public static class Plugin{public static class Log{public static void LogInfo(string s){}public static void LogWarning(string s){System.Console.WriteLine("WARN: "+s);}}}
}
namespace GCCanvas.Services{public static class Logger{public static void Info(string s){}public static void Warn(string s){System.Console.WriteLine("WARN: "+s);}}}

namespace GCCanvas.Services { public static class TranslationState { public static bool IsEnabled => GCCanvas.Config.Translation.Value; } }
namespace GCCanvas.Patches { internal static class PatchManager { internal static bool ImageReady = true; } }
