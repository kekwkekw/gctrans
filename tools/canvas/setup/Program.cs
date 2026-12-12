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
                    if(args.Length<2 || args.Length>3 || (args.Length==3 && args[2]!="--offline")
                        || !new[]{"plan","apply","restore"}.Contains(args[0]))
                        throw new ArgumentException("Setup.exe plan|apply|restore <game-folder> [--offline]");
                    game=args[1];apply=args[0]=="apply";restore=args[0]=="restore";
                }
                var install=new Install(game,args.Contains("--offline"));
                string msg;
                if(!restore && !apply)msg=install.Run(false);
                else using(install.Lock())
                {
                    if(graphical && apply)
                    {
                        var plan=install.Run(false);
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
                if(graphical)MessageBox.Show(ex.Message,"GCCanvas",MessageBoxButtons.OK,MessageBoxIcon.Error);
                else Console.Error.WriteLine(ex.Message);
                return 1;
            }
        }
    }
}
