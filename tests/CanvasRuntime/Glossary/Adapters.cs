namespace HarmonyLib
{
    public class HarmonyPatch : Attribute
    {
        public HarmonyPatch() { }
        public HarmonyPatch(Type type, string name) { }
    }
    public class HarmonyPostfix : Attribute { }
    public class HarmonyPrefix : Attribute { }
}

namespace Il2CppSystem.Collections.Generic
{
    public interface IReadOnlyCollection<T> { int Count { get; } }
    public interface IReadOnlyList<T> : IReadOnlyCollection<T>
    {
        T this[int index] { get; }
        U Cast<U>();
    }
    public class List<T> : System.Collections.Generic.List<T>, IReadOnlyList<T>
    {
        public U Cast<U>() => (U)(object)this;
    }
}

namespace GCCanvas.Services
{
    public static class TranslationState { public static bool IsEnabled = true; }
    public static class Config { public static readonly Holder TranslationLanguage = new(); }
    public class Holder { public string Value => "ko"; }
    public static class Plugin { public static readonly Translator Trans = new(); }
    public class Translator
    {
        public bool TryField(string table, string field, string jp, out string ko)
        {
            ko = jp switch { "歌" => "가곡", "花" => "화초", "絵" => "삽화", _ => null };
            return table == "mNovelKeyWords" && field == "ml_keyword" && ko != null;
        }
        public bool TryForwardLookupMaster(string jp, out string ko) =>
            TryField("mNovelKeyWords", "ml_keyword", jp, out ko);
    }
}

namespace Gc.Database
{
    public record NovelKeyWordCellData(string KeyWord, bool IsSelected = false);
    public record NovelIndexCellData(string Label, int Offset);
}

namespace Gc
{
    using Gc.Database;
    public class DatabaseTopController
    {
        public View keywordList = new();
        public SortButton _sortAndOrderButtonSet = new();
    }
    public class SortButton
    {
        public int Calls;
        public void SortByCurrentSetting() => Calls++;
    }
    public class View
    {
        public bool isActiveAndEnabled = true;
        public int Position;
        public List<NovelKeyWordCellData> Items;
        public List<NovelKeyWordCellData> GetData() => Items;
        public void SetPosition(int i, float x, float y) => Position = i;
    }
    public class Label(string value) { public string text = value; }
    public class NovelKeyWordDetailParts(string jp, string ruby, int id)
    {
        public Label titleText = new(jp), titleRubyText = new(ruby);
        public int GetInstanceID() => id;
    }
}
