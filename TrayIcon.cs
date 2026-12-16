using System.Drawing;
using System.Reflection;
using Forms=System.Windows.Forms;

namespace AudioDial;

public sealed class TrayIcon : IDisposable
{
    readonly Icon icon;
    readonly Forms.NotifyIcon tray;
    readonly Forms.ContextMenuStrip menu;
    public TrayIcon(Action open,Action exit)
    {
        using var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("AudioDial.Tray.ico")
            ??throw new InvalidOperationException("AudioDial tray icon is missing.");
        using var loaded=new Icon(stream);
        icon=(Icon)loaded.Clone();
        menu=new Forms.ContextMenuStrip{ShowImageMargin=false,Renderer=new Forms.ToolStripProfessionalRenderer(new DarkColors())};
        var show=menu.Items.Add("Open AudioDial");
        show.Click+=(_,_)=>open();
        menu.Items.Add(new Forms.ToolStripSeparator());
        var quit=menu.Items.Add("Exit AudioDial");
        quit.Click+=(_,_)=>exit();
        foreach(Forms.ToolStripItem item in menu.Items)item.ForeColor=Color.FromArgb(241,241,241);
        tray=new Forms.NotifyIcon{Icon=icon,Text="AudioDial",ContextMenuStrip=menu,Visible=true};
        tray.DoubleClick+=(_,_)=>open();
    }
    public void Dispose()
    {
        tray.Visible=false;tray.Dispose();menu.Dispose();icon.Dispose();
    }
    sealed class DarkColors : Forms.ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground=>Color.FromArgb(27,27,27);
        public override Color ImageMarginGradientBegin=>Color.FromArgb(27,27,27);
        public override Color ImageMarginGradientMiddle=>Color.FromArgb(27,27,27);
        public override Color ImageMarginGradientEnd=>Color.FromArgb(27,27,27);
        public override Color MenuItemSelected=>Color.FromArgb(74,44,20);
        public override Color MenuItemBorder=>Color.FromArgb(227,121,29);
        public override Color MenuBorder=>Color.FromArgb(61,61,61);
        public override Color SeparatorDark=>Color.FromArgb(61,61,61);
        public override Color SeparatorLight=>Color.FromArgb(61,61,61);
    }
}
