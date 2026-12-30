using System;
using System.Text;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace GCCanvas.Setup
{
    internal static class Preferences
    {
        internal static bool IsCustomCdn(Exception ex) => ex.Data["GCCanvas.Kind"] as string=="custom-cdn";
        internal static IReadOnlyList<string> GetInvalidConfigKeys(Exception ex) =>
            ex.Data["GCCanvas.Kind"] as string=="invalid-config-keys" ? ex.Data["GCCanvas.Keys"] as IReadOnlyList<string> : null;

        static InvalidDataException InvalidKeys(List<string> keys)
        {
            var ex=new InvalidDataException("잘못된 설정값: "+string.Join(", ",keys));
            ex.Data["GCCanvas.Kind"]="invalid-config-keys";
            ex.Data["GCCanvas.Keys"]=keys;
            return ex;
        }

        static Dictionary<string,string> Parse(string text,List<string> fallbackKeys=null)
        {
            var values = new Dictionary<string,string>(StringComparer.Ordinal);
            string section = "";
            int number=0;
            foreach(string raw in text.Split('\n'))
            {
                number++;
                string line=raw.Trim().TrimStart('\uFEFF');
                if (line=="" || line.StartsWith("#") || line.StartsWith(";")) continue;
                if (line.StartsWith("[") && line.EndsWith("]")) { section=line.Substring(1,line.Length-2); continue; }
                int pos=line.IndexOf('=');
                if (section=="" || pos<1)
                {
                    if(fallbackKeys==null)throw new InvalidDataException("설정 형식 오류");
                    fallbackKeys.Add(number+"행");
                    continue;
                }
                string key=section+"."+line.Substring(0,pos).Trim();
                if (values.ContainsKey(key))
                {
                    if(fallbackKeys==null)throw new InvalidDataException("중복 설정 "+key);
                    if(!fallbackKeys.Contains(key))fallbackKeys.Add(key);
                }
                values[key]=line.Substring(pos+1).Trim();
            }
            return values;
        }

        static string Value(string key,string value,string original,string game,bool allowOffline,bool preferStableOnCustomCdn)
        {
            switch(key)
            {
                case "Updates.Mode":
                    if (value.TrimEnd('/')=="https://raw.githubusercontent.com/kekwkekw/gctrans/main") return "stable";
                    if (allowOffline || value=="" || value.Equals("none",StringComparison.OrdinalIgnoreCase)
                        || value.Equals("offline",StringComparison.OrdinalIgnoreCase)
                        || value.IndexOf("anosu/girlscreation-translation",StringComparison.OrdinalIgnoreCase)>=0)
                        return "offline";
                    if(preferStableOnCustomCdn)return "stable";
                    var ex=new InvalidDataException("사용자 CDN 발견. 새 주소로 자동 연결하지 않습니다. 원본을 보존하고 오프라인으로 옮기려면 --offline 옵션을 사용하세요.");
                    ex.Data["GCCanvas.Kind"]="custom-cdn";
                    throw ex;
                case "Translation.CustomPath":
                    if(value=="") return "";
                    if(!Regex.IsMatch(value,@"\A[A-Za-z]:[\\/]") || !Directory.Exists(Install.Io(Path.GetFullPath(Path.Combine(value,"ko")))))
                        throw new InvalidDataException("사용자 번역 폴더를 확인하세요.");
                    return value;
                case "Translation.Font.AssetBundlePath":
                    string path=Path.GetFullPath(Path.Combine(game,"BepInEx","plugins",value));
                    string standard=Path.Combine(game,"BepInEx","plugins","GCMod","fonts",Product.Font);
                    if(string.Equals(path,standard,StringComparison.OrdinalIgnoreCase) &&
                       (!File.Exists(Install.Io(path))||Product.Fonts.Contains(Install.Hash(path)))) return original;
                    if(!File.Exists(Install.Io(path))) throw new InvalidDataException("사용자 지정 폰트가 없습니다.");
                    return value;
                case "Translation.MasterData.EnabledTables":
                    return string.Join(", ", value.Split(',').Select(x=>x.Trim()).Where(x=>x.Length>0));
                case "Translation.Language":
                    if(value=="ko")return value; break;
                case "General.WindowResizeMode":
                    foreach(var option in new[]{"Off","AspectRatio","Free"})
                        if(option.Equals(value,StringComparison.OrdinalIgnoreCase))return option;
                    break;
                case "General.FrameRate":
                    int fps;
                    if(int.TryParse(value,NumberStyles.Integer,CultureInfo.InvariantCulture,out fps))
                        return Math.Max(0,fps).ToString(CultureInfo.InvariantCulture);
                    break;
                default:
                    if(key.EndsWith("Color",StringComparison.Ordinal))
                    {
                        if(!Regex.IsMatch(value,@"\A#?[0-9A-Fa-f]{6}([0-9A-Fa-f]{2})?\z"))break;
                        value=value.TrimStart('#').ToUpperInvariant();
                        return value.Length==6 ? value+"FF":value;
                    }
                    if(original=="true"||original=="false")
                    {
                        bool flag;
                        if(bool.TryParse(value,out flag))return flag?"true":"false";
                        break;
                    }
                    float n;
                    if(float.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out n) &&
                       !float.IsNaN(n) && !float.IsInfinity(n) &&
                       (key=="Message.Text.CharacterSpacing" || (n>=(key=="Message.Text.FaceDilate"?-1:0) && n<=1)))
                        return value;
                    break;
            }
            throw new InvalidDataException("잘못된 설정값: "+key);
        }

        internal static byte[] Convert(byte[] template,byte[] existing,string game,bool allowOffline,
                                       out string custom, out string mode)
            => Convert(template,existing,game,allowOffline,lenient:false,preferStableOnCustomCdn:false,out custom,out mode,out _);

        internal static byte[] Convert(byte[] template,byte[] existing,string game,bool allowOffline,
                                       bool lenient,bool preferStableOnCustomCdn,out string custom,out string mode,
                                       out List<string> fallbackKeys)
        {
            var utf=new UTF8Encoding(false,true);
            string text=utf.GetString(template);
            var values=Parse(text);
            fallbackKeys=new List<string>();
            var before=Parse(existing==null?"":utf.GetString(existing),fallbackKeys);
            var output=new StringBuilder();
            string section="";
            foreach(var raw in text.Split('\n'))
            {
                string line=raw.Trim();
                if (line.StartsWith("["))section=line.Substring(1,line.Length-2);
                if(line==""||line.StartsWith("#")||!line.Contains("=")){output.AppendLine(line);continue;}
                string name=line.Substring(0,line.IndexOf('=')).Trim();
                string key=section+"."+name;
                string old;
                if(key!="General.SettingsSchema"&&before.TryGetValue(key=="Updates.Mode"?"Translation.CDN":key,out old))
                {
                    try { values[key]=Value(key,old,values[key],game,allowOffline,preferStableOnCustomCdn); }
                    catch(Exception ex) when((ex is InvalidDataException && !IsCustomCdn(ex)) ||
                                             ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
                    {
                        if(!fallbackKeys.Contains(key))fallbackKeys.Add(key);
                    }
                }
                if(key=="Updates.Mode" && (allowOffline || values["Translation.CustomPath"]!=""))values[key]="offline";
                output.AppendLine(name+" = "+values[key]);
            }
            if(!lenient && fallbackKeys.Count>0)throw InvalidKeys(fallbackKeys);
            mode=values["Updates.Mode"];
            custom=values["Translation.CustomPath"];
            var result=output.ToString();
            if(Parse(result).Count!=values.Count)throw new InvalidDataException("설정 검증 실패");
            return utf.GetBytes(result);
        }
    }
}
