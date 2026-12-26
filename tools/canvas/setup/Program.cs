using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;

// Opt in to the modern .NET Framework path implementation, including long paths.
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

namespace GCCanvas.Setup
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling",false);
            AppContext.SetSwitch("Switch.System.IO.BlockLongPaths",false);
            bool graphical=args.Length==0;
            try
            {
                string game;
                bool apply=false,restore=false;
                if(graphical)
                {
                    Application.EnableVisualStyles();
                    using(var f=new OpenFileDialog{Title="GCCanvas · GC.exe를 선택하세요",Filter="Girls’ Creation|GC.exe"})
                    {
                        if(f.ShowDialog()!=DialogResult.OK)return 0;
                        game=Path.GetDirectoryName(f.FileName);
                    }
                    var action=MessageBox.Show("예 — 설치 또는 이관\n아니요 — 이전 설치 복구","GCCanvas",MessageBoxButtons.YesNoCancel);
                    if(action==DialogResult.Cancel)return 0;
                    restore=action==DialogResult.No;
                    apply=!restore;
                }
                else
                {
                    if(args.Length<2 || args.Skip(2).Any(flag=>flag!="--offline" && flag!="--force" && flag!="--reset-invalid-config")
                        || !new[]{"plan","apply","restore"}.Contains(args[0]))
                        throw new ArgumentException("Setup.exe plan|apply|restore <game-folder> [--offline] [--force] [--reset-invalid-config]");
                    game=args[1];apply=args[0]=="apply";restore=args[0]=="restore";
                }
                var flags=args.Skip(2).ToArray();
                bool offline=flags.Contains("--offline"),force=flags.Contains("--force");
                bool lenient=flags.Contains("--reset-invalid-config"),stable=false;
                var install=new Install(game,offline,force,lenient,stable);
                string msg;
                if(!restore && !apply)msg=install.Run(false);
                else using(install.Lock())
                {
                    if(graphical && apply)
                    {
                        string plan;
                        while(true)
                        {
                            try { plan=install.Run(false); break; }
                            catch(InvalidDataException ex)
                            {
                                if(Install.IsForceable(ex))
                                {
                                    if(MessageBox.Show(ex.Message+"\n\n기존 파일을 .GCCanvas-recovery에 백업한 뒤 덮어쓰기 설치를 진행할까요?",
                                        "GCCanvas",MessageBoxButtons.YesNo,MessageBoxIcon.Warning)!=DialogResult.Yes)return 0;
                                    force=true;
                                }
                                else if(Preferences.IsCustomCdn(ex))
                                {
                                    var choice=MessageBox.Show("기존 GCMod.cfg에 사용자 지정 CDN 주소가 있습니다.\n\n예 — 원본 주소를 보존하고 오프라인 모드로 이관\n아니요 — 공식 안정판 채널(stable)로 전환하여 이관\n취소 — 설치 중단",
                                        "GCCanvas",MessageBoxButtons.YesNoCancel,MessageBoxIcon.Warning);
                                    if(choice==DialogResult.Cancel)return 0;
                                    offline=choice==DialogResult.Yes;
                                    stable=choice==DialogResult.No;
                                }
                                else
                                {
                                    var keys=Preferences.GetInvalidConfigKeys(ex);
                                    if(keys==null || keys.Count==0)throw;
                                    if(MessageBox.Show("기존 GCMod.cfg의 일부 항목을 읽을 수 없습니다: "+string.Join(", ",keys)+
                                        "\n\n문제가 있는 항목만 기본값으로 두고 나머지 설정을 이관할까요?\n(원본 GCMod.cfg는 복구 폴더에 백업됩니다)",
                                        "GCCanvas",MessageBoxButtons.YesNo,MessageBoxIcon.Warning)!=DialogResult.Yes)return 0;
                                    lenient=true;
                                }
                                install=new Install(game,offline,force,lenient,stable);
                            }
                        }
                        if(MessageBox.Show(plan+"\n계속할까요?","GCCanvas",MessageBoxButtons.OKCancel)!=DialogResult.OK)return 0;
                    }
                    msg=restore?install.Restore():install.Run(true);
                }
                if(graphical)MessageBox.Show(msg,"GCCanvas");
                else Console.WriteLine(msg);
                return 0;
            }
            catch(Exception ex)
            {
                string message=ex.Message;
                if(ex is UnauthorizedAccessException)
                    message+="\n폴더 쓰기 권한이 부족합니다. 게임이 Program Files에 있다면 Setup.exe를 관리자 권한으로 실행하거나, ZIP 파일 속성에서 '차단 해제'를 확인하세요.";
                if(graphical)MessageBox.Show(message,"GCCanvas",MessageBoxButtons.OK,MessageBoxIcon.Error);
                else Console.Error.WriteLine(message);
                return 1;
            }
        }
    }
}
