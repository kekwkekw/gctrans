using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace GCCanvas.Setup
{
    internal sealed class Install
    {
        const string Legacy="BepInEx/plugins/GCMod/GCMod.dll";
        const string OldCfg="BepInEx/config/GCMod.cfg";
        const string Prefix="BepInEx/plugins/GCCanvas/";
        const string Dll=Prefix+"GCCanvas.dll";
        const string Cfg="BepInEx/config/"+Product.Guid+".cfg";
        const string Store=".GCCanvas-recovery";
        const int MaxRetainedCompletedTransactions = 2;
        readonly string root;
        readonly bool offline;
        static readonly StringComparer Same=StringComparer.OrdinalIgnoreCase;
        static readonly UTF8Encoding Utf=new UTF8Encoding(false,true);

        static string Io(string path)
        {
            if (string.IsNullOrEmpty(path) || path.Length < 248 || path.StartsWith(@"\\?\", StringComparison.Ordinal))
                return path;
            if (path.StartsWith(@"\\", StringComparison.Ordinal))
                return @"\\?\UNC\" + path.Substring(2);
            return @"\\?\" + path;
        }

        internal Install(string game,bool forceOffline)
        {
            root=Path.GetFullPath(game).TrimEnd('\\');
            offline=forceOffline;
            Check(Path.IsPathRooted(root) && root.Length>3 && Directory.Exists(Io(root)),"게임 폴더가 아닙니다.");
            for(var dir=new DirectoryInfo(root); dir!=null; dir=dir.Parent) Safe(dir.FullName);
            Check(File.Exists(Io(At("GC.exe"))),"GC.exe가 있는 폴더를 선택하세요.");
        }

        internal static void Check(bool ok,string msg){if(!ok)throw new InvalidDataException(msg);}
        internal static string Hash(Stream input)
        {
            using(var alg=SHA256.Create())return BitConverter.ToString(alg.ComputeHash(input)).Replace("-","").ToLowerInvariant();
        }
        internal static string Hash(string file)
        {
            string io = Io(file);
            if(!File.Exists(io))return "-";
            using(var stream=File.OpenRead(io))return Hash(stream);
        }
        static void Safe(string file)
        {
            try{Check((File.GetAttributes(Io(file))&FileAttributes.ReparsePoint)==0,"연결된 경로는 변경할 수 없습니다.");}
            catch(FileNotFoundException){}
            catch(DirectoryNotFoundException){}
        }
        string At(string key)
        {
            string path=root;
            foreach(var part in key.Split('/'))
            {
                Check(part.Length>0 && part!="." && !part.EndsWith(".") && !part.EndsWith(" ") &&
                    part.IndexOfAny(Path.GetInvalidFileNameChars())<0 && !Regex.IsMatch(part,@"^(CON|AUX|NUL|PRN|COM[0-9]|LPT[0-9])(\.|$)",RegexOptions.IgnoreCase),
                    "잘못된 배포 경로");
                path=Path.Combine(path,part);
                Safe(path);
            }
            return path;
        }
        // Keep transaction files shallow even when a data key already contains a long digest.
        string Stash(string txn,string area,string key)
        {
            string name = key==Cfg ? key : Hash(new MemoryStream(Utf.GetBytes(key)))+".bin";
            return At(txn+area+"/"+name);
        }
        static void Ready(string file){Directory.CreateDirectory(Io(Path.GetDirectoryName(file)));}
        static void Durable(string path,string data)
        {
            using(var f=new FileStream(Io(path),FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                byte[] raw=Utf.GetBytes(data);
                f.Write(raw,0,raw.Length);f.Flush(true);
            }
        }
        void Closed()
        {
            foreach(var p in Process.GetProcessesByName("GC"))
                using(p) if (Same.Equals(p.MainModule.FileName,At("GC.exe"))) throw new IOException("게임을 닫고 다시 시도하세요.");
        }
        internal IDisposable Lock()
        {
            Closed();
            string path=At(Store+"/lock");
            Ready(path);
            return new FileStream(Io(path),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        }

        static string StripExtended(string path) =>
            path.StartsWith(@"\\?\UNC\", StringComparison.Ordinal) ? @"\\" + path.Substring(8)
            : path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path.Substring(4)
            : path;

        static string TryAssemblyName(string file)
        {
            try
            {
                if (file.Length < 258) return AssemblyName.GetAssemblyName(file).Name;
                string tmp = Path.Combine(Path.GetTempPath(), "gc-asm-" + Guid.NewGuid().ToString("N") + ".dll");
                try
                {
                    File.Copy(Io(file), tmp, true);
                    return AssemblyName.GetAssemblyName(tmp).Name;
                }
                finally { if (File.Exists(tmp)) File.Delete(tmp); }
            }
            catch (BadImageFormatException) { return null; }
            catch (NotSupportedException) { return null; }
            catch (PathTooLongException) { return null; }
        }

        IEnumerable<string> Plugins(string folder)
        {
            string ioFolder = Io(folder);
            if(!Directory.Exists(ioFolder))yield break;
            foreach(var rawFile in Directory.EnumerateFiles(ioFolder,"*.dll"))
            {
                string file = StripExtended(rawFile);
                Safe(file);
                string assembly = TryAssemblyName(file);
                if(Same.Equals(assembly,"GCMod") || Same.Equals(assembly,"GCCanvas") ||
                   Same.Equals(Path.GetFileName(file),"GCMod.dll") || Same.Equals(Path.GetFileName(file),"GCCanvas.dll"))yield return file;
            }
            foreach(var rawDir in Directory.EnumerateDirectories(ioFolder))
            {
                string d = StripExtended(rawDir);
                Safe(d);
                foreach(var file in Plugins(d))yield return file;
            }
        }
        string Inspect()
        {
            string old=Hash(At(Legacy)), current=Hash(At(Dll));
            Check(old=="-" || current=="-","GCMod와 GCCanvas가 모두 설치되어 있습니다.");
            foreach(var path in Plugins(At("BepInEx/plugins")))
                Check(Same.Equals(path,At(Legacy)) || Same.Equals(path,At(Dll)), "별도 경로에 중복 모드가 있습니다.");
            if(old!="-")Check(Product.Legacy.Contains(old),"확인되지 않은 GCMod입니다. 자동 교체하지 않습니다.");
            if(Product.Kind=="full")Check(old=="-" && (current!="-"||!File.Exists(Io(At("winhttp.dll")))),"기존 로더 또는 모드를 확인하세요. 기존 설치에는 migrate를 사용하세요.");
            else
            {
                Check(Hash(At("BepInEx/core/BepInEx.Core.dll"))==Product.Loader && File.Exists(Io(At("winhttp.dll"))) &&
                      File.Exists(Io(At("doorstop_config.ini"))) && Directory.Exists(Io(At("dotnet"))),"기존 로더를 확인할 수 없습니다.");
                Check(current!="-" || (Product.Kind=="migrate" && old!="-"),"설치 상태와 패키지가 다릅니다.");
            }
            if(current!="-")
                Check(current==Product.DllHash || Product.Upgrades.Contains(current),"검증되지 않은 독립판입니다. 자동 교체하지 않습니다.");
            return old;
        }

        sealed class Change
        {
            internal string Key,Before,After;
            internal string Row=>Key+"\t"+Before+"\t"+After;
        }
        static void ReplaceExisting(string staged,string live,Change change)
        {
            string ioStaged = Io(staged), ioLive = Io(live);
            try { File.Replace(ioStaged,ioLive,null); }
            catch(UnauthorizedAccessException)
            {
                // A modify-only account can replace files but cannot reapply even an
                // identical ACL. Retry the atomic operation only for matching files.
                Safe(staged);
                Safe(live);
                if(Hash(live)!=change.Before || Hash(staged)!=change.After ||
                   (File.GetAttributes(ioLive) & (FileAttributes.Encrypted|FileAttributes.ReadOnly))!=0 ||
                   !File.GetAccessControl(ioLive).GetSecurityDescriptorBinaryForm().SequenceEqual(
                       File.GetAccessControl(ioStaged).GetSecurityDescriptorBinaryForm()))throw;
                File.Replace(ioStaged,ioLive,null,ignoreMetadataErrors:true);
            }
        }
        string[] Transactions()
        {
            string folder=Io(At(Store));
            if(!Directory.Exists(folder))return new string[0];
            return Directory.GetDirectories(folder).Select(x=>Path.GetFileName(x))
                .Where(x=>Regex.IsMatch(x,@"\A[0-9]{19}-[0-9a-f]{8}\z")).OrderByDescending(x=>x).ToArray();
        }
        string Active(bool unfinished)
        {
            foreach(var id in Transactions())
            {
                string txn=Store+"/"+id+"/";
                if(!File.Exists(Io(At(txn+"journal"))))continue;
                if(File.Exists(Io(At(txn+"restored"))))return null;
                if(!unfinished || !File.Exists(Io(At(txn+"installed"))))return txn;
                return null;
            }
            return null;
        }
        void PruneCompleted()
        {
            try
            {
                int kept = 0;
                foreach(var id in Transactions())
                {
                    string txn = Store + "/" + id + "/";
                    if(!File.Exists(Io(At(txn+"installed"))) && !File.Exists(Io(At(txn+"restored"))))
                        continue;
                    if(++kept <= MaxRetainedCompletedTransactions) continue;
                    string dir = At(Store + "/" + id);
                    try { Directory.Delete(Io(dir), true); }
                    catch { /* Best-effort recovery pruning; never fail a completed installation. */ }
                }
            }
            catch { /* Best-effort recovery pruning. */ }
        }

        internal string Run(bool apply)
        {
            Closed();
            Check(Active(true)==null,"완료되지 않은 설치가 있습니다. 먼저 복구를 실행하세요.");
            string old=Inspect();
            var changes=new List<Change>();
            var keys=new HashSet<string>(Same);
            string txn=Store+"/"+DateTime.UtcNow.Ticks.ToString("D19")+"-"+Guid.NewGuid().ToString("N").Substring(0,8)+"/";
            string mode="신규 설정 유지", custom="";
            string oldCfg=Hash(At(OldCfg)),newCfg=Hash(At(Cfg));
            if(old!="-")changes.Add(new Change{Key=Legacy,Before=old,After="-"});
            string zip=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"payload.zip");
            using(var raw=File.OpenRead(Io(zip)))
            {
                Check(Hash(raw)==Product.PayloadHash,"배포 파일 검증 실패");
                raw.Position=0;
                using(var z=new ZipArchive(raw,ZipArchiveMode.Read))
                {
                    long total=z.Entries.Sum(e=>e.Length);
                    if(apply)Check(new DriveInfo(Path.GetPathRoot(root)).AvailableFreeSpace > 3*total+128*1024*1024,"백업 공간이 부족합니다.");
                    foreach(var e in z.Entries.OrderBy(e=>e.FullName==Dll?1:0))
                    {
                        string k=e.FullName;
                        Check(keys.Add(k) && (k==Cfg || k.StartsWith(Prefix,StringComparison.Ordinal) ||
                            (Product.Kind=="full" && (k.StartsWith("dotnet/",StringComparison.Ordinal) || k.StartsWith("BepInEx/core/",StringComparison.Ordinal) ||
                            k=="winhttp.dll" || k=="doorstop_config.ini" || k==".doorstop_version"))),"배포 대상이 잘못되었습니다.");
                        string live=At(k), before=Hash(live);
                        if(k==Cfg && before!="-")continue;
                        byte[] bytes;
                        using(var src=e.Open())using(var mem=new MemoryStream()){src.CopyTo(mem);bytes=mem.ToArray();}
                        if(k==Cfg)
                            bytes=Preferences.Convert(bytes,old!="-" && oldCfg!="-"?File.ReadAllBytes(Io(At(OldCfg))):null,root,offline,out custom,out mode);
                        string after=Hash(new MemoryStream(bytes));
                        if(before==after)continue;
                        Check(before=="-" || (k.StartsWith(Prefix,StringComparison.Ordinal) && File.Exists(Io(At(Dll))) && Product.Kind!="full"),
                              "기존 파일과 충돌합니다. "+k);
                        changes.Add(new Change{Key=k,Before=before,After=after});
                        if(apply)
                        {
                            string staged=Stash(txn,"new",k);
                            Ready(staged);
                            using(var dst=new FileStream(Io(staged),FileMode.CreateNew)){dst.Write(bytes,0,bytes.Length);dst.Flush(true);}
                        }
                    }
                }
            }
            Check(keys.Contains(Dll)&&keys.Contains(Cfg)&&keys.Contains(Prefix+"data/ko/edition.json"),"필수 파일 누락");
            if(changes.Count==0)return "이미 같은 버전입니다. 변경 없음.";
            var plan="GCCanvas "+Product.Version+" ("+Product.Kind+")\n"+root+"\n변경 파일 "+changes.Count+
                "\n데이터 모드 "+mode+(custom!=""?" / 사용자 자료 우선":"")+
                (old=="-"?"":"\n기존 GCMod.dll 비활성화. 기존 설정·번역·Utility 보존.")+
                "\n복구 위치: "+(apply?txn:Store);
            if(!apply)return plan;
            Check(oldCfg==Hash(At(OldCfg))&&newCfg==Hash(At(Cfg))&&old==Inspect(),"설치 중 설정이 변경됐습니다.");
            Ready(At(txn+"plan"));
            if(oldCfg!="-")File.Copy(Io(At(OldCfg)),Io(At(txn+"GCMod.cfg")));
            foreach(var c in changes.Where(x=>x.Before!="-"))
            {
                var copy=Stash(txn,"original",c.Key);
                Ready(copy);
                File.Copy(Io(At(c.Key)),Io(copy));
                Check(Hash(copy)==c.Before,"백업 확인 실패");
            }
            Closed();
            Durable(At(txn+"plan"),string.Join("\n",changes.Select(c=>c.Row)));
            File.Move(Io(At(txn+"plan")),Io(At(txn+"journal")));
            try
            {
#if INSTALLER_TEST
                int counter=0;
#endif
                foreach(var c in changes)
                {
                    string live=At(c.Key);
                    Check(Hash(live)==c.Before,"설치 도중 파일이 변경됐습니다.");
                    if(c.Key==Legacy || c.Key==Dll)Closed();
                    if(c.After!="-")Check(Hash(Stash(txn,"new",c.Key))==c.After,"임시 파일 검사 실패");
                    if(c.Key==Legacy)File.Move(Io(live),Io(At(txn+"disabled.bin")));
                    else
                    {
                        Ready(live);
                        if(c.Before=="-")File.Move(Io(Stash(txn,"new",c.Key)),Io(live));
                        else ReplaceExisting(Stash(txn,"new",c.Key),live,c);
                    }
                    Check(Hash(live)==c.After,"설치 검증 실패");
#if INSTALLER_TEST
                    if(++counter==int.Parse(Environment.GetEnvironmentVariable("CANVAS_TEST_BREAK")??"0"))Environment.Exit(87);
#endif
                }
                Check(Hash(At(Dll))==Product.DllHash && !File.Exists(Io(At(Legacy))),"플러그인 확인 실패");
                Durable(At(txn+"installed"),Product.Version);
                PruneCompleted();
                return plan+"\n설치 완료. 첫 실행은 평소 사용하는 게임 런처를 이용하세요.";
            }
            catch {Rollback(txn);throw;}
        }

        internal string Restore()
        {
            string txn=Active(true)??Active(false);
            if(txn==null)return "복구 대상 없음.";
            return Rollback(txn);
        }

        string Rollback(string txn)
        {
            Closed();
            var entries=File.ReadAllLines(Io(At(txn+"journal")),Utf).Reverse().Select(line=>line.Split('\t')).ToList();
            foreach(var cols in entries)
            {
                Check(cols.Length==3,"잘못된 복구 기록");
                var key=cols[0];
                Check(key==Legacy || key==Cfg || key.StartsWith(Prefix,StringComparison.Ordinal) ||
                    key.StartsWith("BepInEx/core/",StringComparison.Ordinal)||key.StartsWith("dotnet/",StringComparison.Ordinal)||
                    key=="winhttp.dll"||key=="doorstop_config.ini"||key==".doorstop_version","복구 범위 오류");
                string actual=Hash(At(key));
                if(actual==cols[1])continue;
                Check(actual==cols[2] || actual=="-" || key==Cfg,"설치 후 변경된 파일이 있습니다. "+key);
                if(cols[1]!="-")Check(Hash(Stash(txn,"original",key))==cols[1],"복구 원본 확인 실패");
            }
            foreach(var cols in entries)
            {
                string k=cols[0], live=At(k);
                string actual=Hash(live);
                if(actual==cols[1])continue;
                Check(actual==cols[2] || actual=="-" || k==Cfg,"복구 도중 파일이 변경됐습니다.");
                if(actual!="-")
                {
                    string retained=Stash(txn,"replaced",k);
                    Ready(retained);
                    File.Move(Io(live),Io(retained));
                }
                if(cols[1]!="-")
                {
                    string back=At(txn+"restore-"+Guid.NewGuid().ToString("N"));
                    File.Copy(Io(Stash(txn,"original",k)),Io(back));
                    File.Move(Io(back),Io(live));
                }
                Check(Hash(live)==cols[1],"복구 확인 실패");
            }
            Durable(At(txn+"restored"),"ok");
            return "이전 설치 상태를 복원했습니다. 변경한 설정은 복구 폴더에 보존했습니다.";
        }
    }
}
