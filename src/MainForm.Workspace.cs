using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace VisionDesk {
    public sealed partial class MainForm {
        TableLayoutPanel workspaceShell;
        Control workspaceNavigation,workspaceArchive;
        SplitContainer workspaceSplit;
        FlowLayoutPanel workspaceTop,workspaceActions;
        readonly ToolTip workspaceHints=new ToolTip();
        bool sidebarOpen,archiveOpen,workspaceLayout;

        void InitializeWorkspace(TableLayoutPanel shell,Control nav,SplitContainer split) {
            workspaceShell=shell;
            workspaceNavigation=nav;
            workspaceSplit=split;
            workspaceArchive=viewerBody.GetControlFromPosition(0,2);
            workspaceTop=new FlowLayoutPanel{Dock=DockStyle.Fill,Margin=Padding.Empty};
            workspaceActions=new FlowLayoutPanel{Dock=DockStyle.Fill,Margin=Padding.Empty};
            workspaceTop.Controls.Add(Button("← Устройства",delegate {
                if(fullScreen)ToggleFullScreen();
                tabs.SelectedIndex=1;
            },false,110));
            workspaceTop.Controls.Add(Button("Список",delegate{sidebarOpen=!sidebarOpen;ApplyWorkspace();},false,75));
            workspaceTop.Controls.Add(new Label{Text="Камер",AutoSize=true,Padding=new Padding(0,10,0,0)});
            workspaceTop.Controls.Add(layoutMode);
            chooseCameras=Button("Выбрать камеры",async delegate{await ChooseCameras();},false,145);
            workspaceTop.Controls.Add(chooseCameras);
            var fullscreen=Button("Весь экран",ToggleFullScreen,false,100);
            workspaceTop.Controls.Add(fullscreen);
            workspaceHints.SetToolTip(fullscreen,"Esc — выйти из полноэкранного просмотра");

            title.Font=new Font("Segoe UI",11,FontStyle.Bold);
            title.AutoEllipsis=true;
            title.Width=145;
            title.Height=32;
            title.Padding=new Padding(2,8,0,0);
            workspaceActions.Controls.AddRange(new Control[]{title,play,stop,sound,screenshot,streamQuality});
            workspaceActions.Controls.Add(Button("Архив",delegate{archiveOpen=!archiveOpen;ApplyWorkspace();RefreshArchiveCatalogue();},false,75));
            viewerBody.Controls.Add(workspaceTop,0,0);
            viewerBody.Controls.Add(workspaceActions,0,1);
            workspaceTop.SizeChanged+=delegate{ApplyWorkspace();};
            workspaceActions.SizeChanged+=delegate{ApplyWorkspace();};
            workspaceArchive.SizeChanged+=delegate{ApplyWorkspace();};
            workspaceHints.SetToolTip(from,"Начало по местному времени регистратора");
            workspaceHints.SetToolTip(until,"Конец по местному времени регистратора");
            tabs.SelectedIndexChanged+=delegate{ApplyWorkspace();};
            ApplyWorkspace();
        }
        static int ToolbarHeight(FlowLayoutPanel panel) {
            int rows=1,at=0;foreach(Control control in panel.Controls){if(!control.Visible)continue;int width=control.Width+control.Margin.Horizontal;if(at>0&&at+width>panel.ClientSize.Width){rows++;at=0;}at+=width;}return rows*39;
        }
        void ApplyWorkspace() {
            if(workspaceShell==null||workspaceLayout)return;workspaceLayout=true;
            try {
                bool viewing=tabs.SelectedIndex==2,focus=viewing&&fullScreen;
                workspaceShell.SuspendLayout();
                workspaceShell.Padding=viewing?new Padding(focus?0:4):new Padding(12,8,12,0);
                workspaceNavigation.Visible=!viewing;
                workspaceShell.RowStyles[1].Height=viewing?(focus?0:29):62;
                workspaceShell.RowStyles[2].Height=viewing?0:64;
                var statusLayout=(TableLayoutPanel)workspaceShell.GetControlFromPosition(0,1);
                var copy=statusLayout.GetControlFromPosition(1,0);
                copy.Dock=DockStyle.Top;
                copy.Height=viewing?25:35;
                copy.Margin=new Padding(0,1,4,0);
                status.Padding=viewing?new Padding(4,5,4,0):new Padding(5,8,8,0);
                workspaceSplit.Panel1Collapsed=focus||!sidebarOpen;
                workspaceSplit.Panel2.Padding=new Padding(2,0,2,0);
                workspaceTop.Visible=workspaceActions.Visible=!focus;
                workspaceArchive.Visible=!focus&&archiveOpen;
                if(!focus&&archiveOpen){
                    int archiveHeight=ToolbarHeight(archiveActions);
                    ((TableLayoutPanel)workspaceArchive).RowStyles[0].Height=archiveHeight;
                    viewerBody.RowStyles[2].Height=archiveHeight+75;
                }else viewerBody.RowStyles[2].Height=0;
                video.Margin=new Padding(0,2,0,2);
                workspaceShell.ResumeLayout(true);
                viewerBody.PerformLayout();
                viewerBody.RowStyles[0].Height=focus?0:ToolbarHeight(workspaceTop);
                viewerBody.RowStyles[1].Height=focus?0:ToolbarHeight(workspaceActions);
                viewerBody.PerformLayout();
                LayoutVideo();
            }finally{workspaceLayout=false;}
        }
        void UpdateWallProgress() {
            if(!IsWallMode||changingLayout||tabs.SelectedIndex!=2||archiveExportCancellation!=null)return;var tile=wall.Active;diagnostic=tile.Diagnostic;
            int assigned=wall.Tiles.Count(t=>t.Camera!=null),ready=wall.Tiles.Count(t=>t.Playing),waiting=wall.Tiles.Count(t=>t.Starting);
            string progress=(activeArchive==null?"В эфире ":"Архив "+activeArchive.Caption+" · ")+ready+" из "+assigned+" · подключается: "+waiting;
            if(tile.Camera!=null&&!tile.Playing&&tile.StatusText.Length>0)progress+=" · Ячейка "+(tile.Index+1)+": "+tile.StatusText.Replace("\n"," ");
            SetStatus(progress);
        }
    }
}
