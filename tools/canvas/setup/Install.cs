using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Reflection;
using System.Runtime.InteropServices;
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
        readonly bool offline,allowForce,lenientConfig,preferStableOnCustomCdn;
        static readonly StringComparer Same=StringComparer.OrdinalIgnoreCase;
        static readonly UTF8Encoding Utf=new UTF8Encoding(false,true);

        internal static string Io(string path)
        {
            if (string.IsNullOrEmpty(path) || path.Length < 248 || path.StartsWith(@"\\?\", StringComparison.Ordinal))
                return path;
            if (path.StartsWith(@"\\", StringComparison.Ordinal))
                return @"\\?\UNC\" + path.Substring(2);
            return @"\\?\" + path;
        }

        internal Install(string game,bool forceOffline,bool allowForce=false,bool lenientConfig=false,bool preferStableOnCustomCdn=false)
        {
            root=Path.GetFullPath(game).TrimEnd('\\');
            offline=forceOffline;
            this.allowForce=allowForce;
            this.lenientConfig=lenientConfig;
            this.preferStableOnCustomCdn=preferStableOnCustomCdn;
            Check(Path.IsPathRooted(root) && root.Length>3 && Directory.Exists(Io(root)),"게임 폴더가 아닙니다.");
            string setup=Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory).TrimEnd('\\');
            if(Same.Equals(setup,root) || setup.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("설치 파일(Setup.exe)이 게임 폴더 안에 있습니다. 게임 폴더 밖의 새 폴더에 압축을 푼 뒤 다시 실행하세요.");
            for(var dir=new DirectoryInfo(root); dir!=null; dir=dir.Parent) Safe(dir.FullName);
            Check(File.Exists(Io(At("GC.exe"))),"GC.exe가 있는 폴더를 선택하세요.");
        }

        internal static void Check(bool ok,string msg){if(!ok)throw new InvalidDataException(msg);}
        internal static InvalidDataException Forceable(string msg)
        {
            var ex=new InvalidDataException(msg);
            ex.Data["GCCanvas.Kind"]="forceable";
            return ex;
        }
        internal static bool IsForceable(Exception ex) => ex.Data["GCCanvas.Kind"] as string=="forceable";
        internal static string Hash(Stream input)
        {
            using(var alg=SHA256.Create())return BitConverter.ToString(alg.ComputeHash(input)).Replace("-","").ToLowerInvariant();
        }
        internal static string Hash(string file)
        {
            string io = Io(file);
            if(!File.Exists(io))return "-";
            string digest = null;
            RetryIo(() => { using(var stream=File.OpenRead(io)) digest=Hash(stream); }, locksOnly:true);
            return digest;
        }
        [StructLayout(LayoutKind.Explicit,Size=592)]
        struct WIN32_FIND_DATAW
        {
            [FieldOffset(36)] internal uint dwReserved0;
        }
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern IntPtr FindFirstFileW(string path,out WIN32_FIND_DATAW data);
        [DllImport("kernel32.dll")]
        static extern bool FindClose(IntPtr handle);

        static bool IsCloudFile(string io)
        {
            if(io.Length>Path.GetPathRoot(io).Length)io=io.TrimEnd('\\');
            WIN32_FIND_DATAW data;
            var handle=FindFirstFileW(io,out data);
            if(handle==new IntPtr(-1))return false;
            try
            {
                uint tag=data.dwReserved0;
                return tag==0x80000021u || (tag & 0xFFFF0FFFu)==0x9000001Au;
            }
            finally { FindClose(handle); }
        }
        static void Safe(string file)
        {
            string io=Io(file);
            try
            {
                if((File.GetAttributes(io)&FileAttributes.ReparsePoint)!=0)
                    Check(IsCloudFile(io),"연결된 경로는 변경할 수 없습니다.");
            }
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
                using(p)
                {
                    try
                    {
                        if(Same.Equals(p.MainModule.FileName,At("GC.exe")))throw new IOException("게임을 닫고 다시 시도하세요.");
                    }
                    catch(System.ComponentModel.Win32Exception)
                    {
                        throw new IOException("실행 중인 게임(GC.exe)이 감지되었습니다. 게임을 완전히 종료한 뒤 다시 시도하세요.");
                    }
                    catch(InvalidOperationException) { /* Process exited. */ }
                }
        }
        static readonly int[] RetryDelays={50,150,300};
        static void RetryIo(Action action, bool locksOnly=false)
        {
            for(int i=0;;i++)
            {
                try { action(); return; }
                // Hashing retries only sharing/lock violations. Never hide a disappearing file.
                catch(IOException ex) when(i<RetryDelays.Length && (!locksOnly ||
                    ex.HResult==unchecked((int)0x80070020) || ex.HResult==unchecked((int)0x80070021)))
                {
                    System.Threading.Thread.Sleep(RetryDelays[i]);
                }
            }
        }
        void TryCheckFreeSpace(long neededBytes)
        {
            long available;
            try { available=new DriveInfo(Path.GetPathRoot(root)).AvailableFreeSpace; }
            catch(ArgumentException) { return; }
            catch(DriveNotFoundException) { return; }
            catch(IOException) { return; }
            Check(available>=neededBytes,"백업 공간이 부족합니다.");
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
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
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
            Check(old=="-" || current=="-","GCMod.dll과 GCCanvas.dll이 함께 설치되어 있습니다. 게임을 종료하고 두 설정을 백업하세요. GCCanvas 유지 시 GCMod/GCMod.dll을, GCMod 이관 시 GCCanvas/GCCanvas.dll을 BepInEx/plugins 밖으로 옮기세요. 각각 update 또는 migrate를 사용하세요. 기존 GCCanvas 설정이 우선합니다. 로더 복구가 필요하면 정리 후 full을 사용하세요.");
            foreach(var path in Plugins(At("BepInEx/plugins")))
                if(!Same.Equals(path,At(Legacy)) && !Same.Equals(path,At(Dll)))
                    throw new InvalidOperationException("중복 모드가 있습니다. 다음 파일을 BepInEx/plugins 밖으로 옮긴 뒤 다시 실행하세요.\n" + path.Substring(root.Length+1));
            if(Product.Kind=="full")
            {
                if(old!="-" && !allowForce)
                    throw Forceable("기존 GCMod가 있습니다. 로더가 정상이면 migrate를 사용하세요. 로더 복구와 이관을 함께 하려면 전체 설치를 계속하세요. 명령줄에서는 --force 옵션이 필요합니다.");
            }
            else
            {
                string loader=Hash(At("BepInEx/core/BepInEx.Core.dll"));
                Check(loader!="-" && File.Exists(Io(At("winhttp.dll"))) &&
                      File.Exists(Io(At("doorstop_config.ini"))) && Directory.Exists(Io(At("dotnet"))),
                      "BepInEx 로더가 없거나 손상되었습니다. 전체 설치 패키지(full)로 복구 설치하세요.");
                if(!allowForce)
                {
                    if(loader!=Product.Loader)throw Forceable("기존 BepInEx 로더를 확인할 수 없습니다. 계속하려면 --force 옵션을 사용하세요.");
                    if(old!="-" && !Product.Legacy.Contains(old))throw Forceable("확인되지 않은 GCMod입니다. 계속하려면 --force 옵션을 사용하세요.");
                    if(current!="-" && current!=Product.DllHash && !Product.Upgrades.Contains(current))
                        throw Forceable("검증되지 않은 독립판입니다. 계속하려면 --force 옵션을 사용하세요.");
                }
                Check(current!="-" || (Product.Kind=="migrate" && old!="-"),old!="-"
                    ? "기존 GCMod를 이관하려면 migrate를 사용하세요. 로더 복구도 필요하면 full을 사용하세요."
                    : "설치된 모드가 없습니다. 신규 설치는 full을 사용하세요.");
            }
            return old;
        }

        sealed class Change
        {
            internal string Key,Before,After;
            internal long NewBytes;
            internal ZipArchiveEntry Entry;
            internal byte[] Config;
            internal string Row=>Key+"\t"+Before+"\t"+After;
        }
        static void ReplaceExisting(string staged,string live,Change change)
        {
            string ioStaged = Io(staged), ioLive = Io(live);
            try { RetryIo(()=>File.Replace(ioStaged,ioLive,null)); }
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
                RetryIo(()=>File.Replace(ioStaged,ioLive,null,ignoreMetadataErrors:true));
            }
        }
        string[] Transactions()
        {
            string folder=Io(At(Store));
            if(!Directory.Exists(folder))return new string[0];
            return Directory.GetDirectories(folder).Select(x=>Path.GetFileName(x))
                .Where(x=>Regex.IsMatch(x,@"\A[0-9]{19}-[0-9a-f]{8}\z")).OrderByDescending(x=>x,StringComparer.Ordinal).ToArray();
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
            long ticks=DateTime.UtcNow.Ticks;
            var first=Transactions().FirstOrDefault();
            if(first!=null)
            {
                long last;
                Check(long.TryParse(first.Substring(0,19),out last) && last<long.MaxValue,
                    "복구 기록의 순번을 확인할 수 없습니다. 복구 폴더를 확인하세요.");
                ticks=Math.Max(ticks,last+1);
            }
            string id=Store+"/"+ticks.ToString("D19",System.Globalization.CultureInfo.InvariantCulture)
                +"-"+Guid.NewGuid().ToString("N").Substring(0,8);
            bool staging=false;
            try { return Execute(apply,id+"/",ref staging); }
            catch
            {
                if(staging)
                {
                    try
                    {
                        string dir=At(id);
                        if(!File.Exists(Io(At(id+"/journal"))))Directory.Delete(Io(dir),true);
                    }
                    catch { /* Preserve the original error if cleanup is blocked. */ }
                }
                throw;
            }
        }

        string Execute(bool apply,string txn,ref bool staging)
        {
            string old=Inspect();
            var changes=new List<Change>();
            var keys=new HashSet<string>(Same);
            string mode="신규 설정 유지", custom="";
            int leftovers=0;
            string oldCfg=Hash(At(OldCfg)),newCfg=Hash(At(Cfg));
            if(old!="-")changes.Add(new Change{Key=Legacy,Before=old,After="-"});
            string zip=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"payload.zip");
            Check(File.Exists(Io(zip)),"payload.zip이 없습니다. 같은 배포 ZIP의 모든 파일을 새 폴더에 압축 해제하세요.");
            using(var raw=File.OpenRead(Io(zip)))
            {
                Check(Hash(raw)==Product.PayloadHash,"payload.zip 검증 실패. Setup.exe와 같은 배포 ZIP을 새 폴더에 다시 압축 해제하세요.");
                raw.Position=0;
                using(var z=new ZipArchive(raw,ZipArchiveMode.Read))
                {
                    foreach(var e in z.Entries.OrderBy(e=>e.FullName==Dll?1:0))
                    {
                        string k=e.FullName;
                        Check(keys.Add(k) && (k==Cfg || k.StartsWith(Prefix,StringComparison.Ordinal) ||
                            (Product.Kind=="full" && (k.StartsWith("dotnet/",StringComparison.Ordinal) || k.StartsWith("BepInEx/core/",StringComparison.Ordinal) ||
                            k=="winhttp.dll" || k=="doorstop_config.ini" || k==".doorstop_version"))),"배포 대상이 잘못되었습니다.");
                        string live=At(k), before=Hash(live);
                        if(k==Cfg && before!="-")continue;
                        byte[] config=null;
                        string after;
                        using(var src=e.Open())
                        {
                            if(k==Cfg)
                            {
                                using(var mem=new MemoryStream())
                                {
                                    src.CopyTo(mem);
                                    config=Preferences.Convert(mem.ToArray(),old!="-" && oldCfg!="-"?File.ReadAllBytes(Io(At(OldCfg))):null,
                                        root,offline,lenientConfig,preferStableOnCustomCdn,out custom,out mode,out _);
                                }
                                after=Hash(new MemoryStream(config));
                            }
                            else after=Hash(src);
                        }
                        if(before==after)continue;
                        if(before!="-" && Product.Kind=="full")
                        {
                            if(!allowForce)throw Forceable("기존 모드 또는 로더 파일이 감지되었습니다. 기존 파일은 .GCCanvas-recovery에 백업한 뒤 전체 복구 설치를 진행합니다(기존 GCCanvas.cfg 및 번역 캐시는 유지). 계속하려면 --force 옵션을 사용하세요.");
                        }
                        else if(before!="-")
                        {
                            Check(k.StartsWith(Prefix,StringComparison.Ordinal),"기존 파일과 충돌합니다. "+k);
                            if(!File.Exists(Io(At(Dll))))
                            {
                                Check(Product.Kind=="migrate" && old!="-","설치 상태가 변경됐습니다. 다시 확인하세요.");
                                if(!allowForce)
                                    throw Forceable("GCCanvas.dll 없이 이전 설치 파일이 남아 있습니다. "+k+" 등 배포본과 다른 파일을 백업하고 교체하려면 계속하세요. 명령줄에서는 --force 옵션이 필요합니다.");
                                leftovers++;
                            }
                        }
                        changes.Add(new Change{Key=k,Before=before,After=after,Entry=e,Config=config,NewBytes=config?.LongLength??e.Length});
                    }
                    Check(keys.Contains(Dll)&&keys.Contains(Cfg)&&keys.Contains(Prefix+"data/ko/edition.json"),"필수 파일 누락");
                    if(apply && changes.Count!=0)
                    {
                        long changedBytes=changes.Sum(c=>c.NewBytes);
                        TryCheckFreeSpace(2*changedBytes+64L*1024*1024);
                        string directory=Io(At(txn.TrimEnd('/')));
                        Check(!Directory.Exists(directory),"이미 존재하는 설치 기록입니다.");
                        Directory.CreateDirectory(directory);
                        staging=true;
                        foreach(var c in changes.Where(x=>x.Entry!=null))
                        {
                            string staged=Stash(txn,"new",c.Key);
                            Ready(staged);
                            using(var src=c.Config==null?c.Entry.Open():new MemoryStream(c.Config))
                            using(var dst=new FileStream(Io(staged),FileMode.CreateNew)){src.CopyTo(dst);dst.Flush(true);}
                        }
                    }
                }
            }
            if(changes.Count==0)return "이미 같은 버전입니다. 변경 없음.";
            var plan="GCCanvas "+Product.Version+" ("+Product.Kind+")\n"+root+"\n변경 파일 "+changes.Count+
                (leftovers==0?"":"\nGCCanvas 잔여 파일 "+leftovers+"개 백업 후 교체")+
                "\n데이터 모드 "+mode+(custom!=""?" / 사용자 자료 우선":"")+
                (old=="-"?"":"\n기존 GCMod.dll 비활성화. 기존 설정·번역·Utility 보존.")+
                "\n복구 위치: "+(apply?txn:Store);
            if(!apply)return plan;
#if INSTALLER_TEST
            if(Environment.GetEnvironmentVariable("CANVAS_TEST_PREJOURNAL")=="1")
                throw new IOException("Test failure before journal");
#endif
            Check(oldCfg==Hash(At(OldCfg))&&newCfg==Hash(At(Cfg))&&old==Inspect(),"설치 중 설정이 변경됐습니다.");
            Ready(At(txn+"plan"));
            if(oldCfg!="-")RetryIo(()=>File.Copy(Io(At(OldCfg)),Io(At(txn+"GCMod.cfg"))));
            foreach(var c in changes.Where(x=>x.Before!="-"))
            {
                var copy=Stash(txn,"original",c.Key);
                Ready(copy);
                RetryIo(()=>File.Copy(Io(At(c.Key)),Io(copy)));
                Check(Hash(copy)==c.Before,"백업 검증 실패. 파일 잠금과 남은 공간을 확인하세요. "+c.Key);
            }
            Closed();
            Durable(At(txn+"plan"),string.Join("\n",changes.Select(c=>c.Row)));
            RetryIo(()=>File.Move(Io(At(txn+"plan")),Io(At(txn+"journal"))));
            staging=false;
            try
            {
#if INSTALLER_TEST
                int counter=0;
#endif
                foreach(var c in changes)
                {
                    string live=At(c.Key);
                    Check(Hash(live)==c.Before,"설치 도중 파일 변경 감지. 게임과 동기화 프로그램을 닫고 다시 시도하세요. "+c.Key);
                    if(c.Key==Legacy || c.Key==Dll)Closed();
                    if(c.After!="-")Check(Hash(Stash(txn,"new",c.Key))==c.After,"임시 파일 검증 실패. 저장 공간과 보안 프로그램의 격리 기록을 확인하세요. "+c.Key);
                    if(c.Key==Legacy)RetryIo(()=>File.Move(Io(live),Io(At(txn+"disabled.bin"))));
                    else
                    {
                        Ready(live);
                        if(c.Before=="-")RetryIo(()=>File.Move(Io(Stash(txn,"new",c.Key)),Io(live)));
                        else ReplaceExisting(Stash(txn,"new",c.Key),live,c);
                    }
                    Check(Hash(live)==c.After,"설치 후 검증 실패. 대상 파일과 복구 기록을 확인하세요. "+c.Key);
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
            string result=Rollback(txn);
            PruneCompleted();
            return result;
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
                    RetryIo(()=>File.Move(Io(live),Io(retained)));
                }
                if(cols[1]!="-")
                {
                    string back=At(txn+"restore-"+Guid.NewGuid().ToString("N"));
                    RetryIo(()=>File.Copy(Io(Stash(txn,"original",k)),Io(back)));
                    RetryIo(()=>File.Move(Io(back),Io(live)));
                }
                Check(Hash(live)==cols[1],"복구 확인 실패");
            }
            Durable(At(txn+"restored"),"ok");
            return "이전 설치 상태를 복원했습니다. 변경한 설정은 복구 폴더에 보존했습니다.";
        }
    }
}
