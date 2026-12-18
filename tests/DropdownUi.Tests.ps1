param([string]$OutputDirectory)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot
Add-Type -AssemblyName System.Windows.Forms,System.Drawing
Add-Type -Path @((Join-Path $repo 'TrayTheme.cs'),(Join-Path $repo 'ProfilesUi.cs')) -ReferencedAssemblies System.Windows.Forms,System.Drawing,UIAutomationProvider,UIAutomationTypes,WindowsBase
Add-Type @'
using System;
using System.Drawing;
using System.Runtime.InteropServices;
public static class DropdownProbe {
    sealed class OpeningProbe : System.Windows.Forms.NativeWindow {
        internal bool Printed;
        protected override void WndProc(ref System.Windows.Forms.Message message) {
            if(message.Msg==0x317) Printed=true; // The native slide captures the list with WM_PRINT.
            base.WndProc(ref message);
        }
    }
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct Info { public int Size; public Rect Item,Button; public int State; public IntPtr Combo,Edit,List; }
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr window,int message,IntPtr wparam,IntPtr lparam);
    [DllImport("user32.dll")] static extern bool GetComboBoxInfo(IntPtr window,ref Info info);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window,out Rect rect);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window,out Rect rect);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr window,int index);
    [DllImport("user32.dll")] static extern int GetWindowRgn(IntPtr window,IntPtr region);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int left,int top,int right,int bottom);
    [DllImport("gdi32.dll")] static extern bool PtInRegion(IntPtr region,int x,int y);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr handle);
    public static void Key(IntPtr window,int key) {
        SendMessage(window,0x100,(IntPtr)key,IntPtr.Zero);
        SendMessage(window,0x101,(IntPtr)key,IntPtr.Zero);
    }
    static IntPtr Popup(IntPtr window) {
        var info=new Info {Size=Marshal.SizeOf(typeof(Info))};
        if(!GetComboBoxInfo(window,ref info)) throw new Exception("Cannot find dropdown");
        return info.List;
    }
    public static bool OpenWithoutSlide(System.Windows.Forms.ComboBox box) {
        var probe=new OpeningProbe();
        probe.AssignHandle(Popup(box.Handle));
        try {
            box.DroppedDown=true;
            return box.DroppedDown && !probe.Printed;
        } finally { probe.ReleaseHandle(); }
    }
    public static bool HasDarkFrame(IntPtr window) {
        var list=Popup(window);
        return (GetWindowLong(list,-16)&0x00800000)==0 && (GetWindowLong(list,-20)&0x00000200)==0;
    }
    public static bool HasRoundedCorners(IntPtr window) {
        var list=Popup(window); Rect rect; GetWindowRect(list,out rect);
        var region=CreateRectRgn(0,0,0,0);
        try {
            return GetWindowRgn(list,region)!=0 && !PtInRegion(region,0,0) &&
                !PtInRegion(region,rect.Right-rect.Left-1,rect.Bottom-rect.Top-1) &&
                PtInRegion(region,(rect.Right-rect.Left)/2,(rect.Bottom-rect.Top)/2);
        } finally { DeleteObject(region); }
    }
    public static bool HasJoinedFrame(IntPtr window,bool above,Color surface,Color accent) {
        var list=Popup(window); Rect field,popup;
        GetWindowRect(window,out field); GetWindowRect(list,out popup);
        if(popup.Left!=field.Left || popup.Right!=field.Right || (above?popup.Bottom!=field.Top:popup.Top!=field.Bottom))
            return false;
        int width=popup.Right-popup.Left,height=popup.Bottom-popup.Top;
        int popupSeam=above?height-1:0,outerEdge=above?0:height-1;
        var region=CreateRectRgn(0,0,0,0);
        try {
            if(GetWindowRgn(list,region)==0 || !PtInRegion(region,0,popupSeam) || !PtInRegion(region,width-1,popupSeam) ||
                !PtInRegion(region,width/2,outerEdge) ||
                PtInRegion(region,0,outerEdge) || PtInRegion(region,width-1,outerEdge)) return false;
        } finally { DeleteObject(region); }
        using(var fieldImage=Print(window,field))
        using(var listImage=Print(list,popup)) {
            int fieldSeam=above?0:fieldImage.Height-1;
            int color=surface.ToArgb();
            // Sample the list background just inside its client edge, before any native scrollbar.
            Rect client;
            if(!GetClientRect(list,out client)) return false;
            foreach(int x in new[]{1,width/2,client.Right-2}) {
                if(fieldImage.GetPixel(x,fieldSeam).ToArgb()!=color || listImage.GetPixel(x,popupSeam).ToArgb()!=color)
                    return false;
            }
            foreach(int x in new[]{0,width-1}) {
                if(fieldImage.GetPixel(x,fieldSeam).ToArgb()!=accent.ToArgb() || listImage.GetPixel(x,popupSeam).ToArgb()!=accent.ToArgb())
                    return false;
            }
            if(fieldImage.GetPixel(width/2,above?fieldImage.Height-1:0).ToArgb()!=accent.ToArgb() ||
                listImage.GetPixel(width/2,outerEdge).ToArgb()!=accent.ToArgb()) return false;
            return true;
        }
    }
    public static bool EraseLeavesColor(IntPtr window,Color expected) {
        using(var bitmap=new Bitmap(24,24)) {
            using(var graphics=Graphics.FromImage(bitmap)) {
                graphics.Clear(Color.White);
                var dc=graphics.GetHdc();
                try { SendMessage(Popup(window),0x14,dc,IntPtr.Zero); }
                finally { graphics.ReleaseHdc(dc); }
            }
            return bitmap.GetPixel(0,0).ToArgb()==expected.ToArgb() && bitmap.GetPixel(23,23).ToArgb()==expected.ToArgb();
        }
    }
    public static void PointAt(IntPtr window,int row,int height,bool click) {
        var list=Popup(window);
        var point=(IntPtr)(((row*height+height/2)<<16)|16);
        SendMessage(list,0x200,IntPtr.Zero,point);
        if(click) { SendMessage(list,0x201,(IntPtr)1,point); SendMessage(list,0x202,IntPtr.Zero,point); }
    }
    static Bitmap Print(IntPtr window,Rect rect) {
        var bitmap=new Bitmap(rect.Right-rect.Left,rect.Bottom-rect.Top);
        try {
            using(var graphics=Graphics.FromImage(bitmap)) {
                IntPtr dc=graphics.GetHdc();
                try { SendMessage(window,0x317,dc,(IntPtr)30); } finally { graphics.ReleaseHdc(dc); }
            }
            return bitmap;
        } catch { bitmap.Dispose(); throw; }
    }
    public static int CheckedRows(IntPtr window,int height,Color accent,string path) {
        var list=Popup(window);
        Rect rect; GetWindowRect(list,out rect);
        using(var bitmap=Print(list,rect)) {
            if(!String.IsNullOrEmpty(path)) bitmap.Save(path,System.Drawing.Imaging.ImageFormat.Png);
            int rows=0;
            for(int y=0;y<bitmap.Height;y++) for(int x=bitmap.Width*3/4;x<bitmap.Width;x++) {
                if(bitmap.GetPixel(x,y).ToArgb()==accent.ToArgb()) { rows|=1<<(y/height); break; }
            }
            return rows;
        }
    }
}
'@ -ReferencedAssemblies System.Drawing,System.Windows.Forms
[Windows.Forms.Application]::EnableVisualStyles()
function Assert($condition,$message) { if(-not $condition) { throw $message } }
if($OutputDirectory) { [void][IO.Directory]::CreateDirectory($OutputDirectory) }
function Test-JoinedFrame($scale) {
    $form=[Windows.Forms.Form]::new()
    try {
        $form.ShowInTaskbar=$false; $form.StartPosition='Manual'; $form.ClientSize=[Drawing.Size]::new(300,100)
        $form.BackColor=[LocalHdrMenu.DialogTheme]::Background
        $combo=[LocalHdrMenu.DialogComboBox]::new()
        $combo.Font=[Drawing.Font]::new('Segoe UI',[single](10*$scale))
        $combo.SetBounds(16,8,240,32)
        $form.Controls.Add($combo)
        $area=[Windows.Forms.Screen]::PrimaryScreen.WorkingArea
        foreach($count in @(1,6,20)) {
            $combo.Items.Clear()
            $combo.Items.AddRange(@(1..$count | ForEach-Object { "Option $_" }))
            # Keep the field and popup on screen together even at 200% scale.
            if($count*$combo.ItemHeight+$form.Height -gt $area.Height) {
                [void][DropdownProbe]::SendMessage($combo.Handle,0x1701,[IntPtr]$combo.MaxDropDownItems,[IntPtr]::Zero) # CB_SETMINVISIBLE
            }
            $combo.SelectedIndex=0
            foreach($above in @($false,$true)) {
                $form.Location=[Drawing.Point]::new($area.Left+32,$area.Top+8)
                $form.Show()
                if($above) {
                    $field=$combo.RectangleToScreen($combo.ClientRectangle)
                    $form.Top+=$area.Bottom-$field.Bottom-3
                }
                Assert ([DropdownProbe]::OpenWithoutSlide($combo)) "Popup slid open at scale $scale (items: $count, opens upward: $above)"
                [Windows.Forms.Application]::DoEvents()
                Assert ([DropdownProbe]::HasJoinedFrame($combo.Handle,$above,[LocalHdrMenu.DialogTheme]::Surface,[LocalHdrMenu.DialogTheme]::Accent)) "Uneven dropdown border or seam at scale $scale (items: $count, opens upward: $above)"
                [DropdownProbe]::Key($combo.Handle,27)
                Assert (-not $combo.DroppedDown -and $combo.SelectedIndex -eq 0) 'Escape did not close the joined popup and keep the selection'
            }
        }
    } finally { $form.Dispose() }
}
foreach($scale in @(1.0,1.25,1.5,2.0)) {
    if(-not [Windows.Forms.SystemInformation]::HighContrast) { Test-JoinedFrame $scale }
    $form=[LocalHdrMenu.ShortcutForm]::new()
    try {
        $form.ShowInTaskbar=$false; $form.StartPosition='Manual'; $form.Location=[Drawing.Point]::new(-30000,-30000)
        $form.Scale([Drawing.SizeF]::new($scale,$scale)); $form.Font=[Drawing.Font]::new('Segoe UI',[single](10*$scale))
        $form.AddPreset('sample','Gaming'); $form.Preset.SelectedIndex=0
        $form.Show(); [Windows.Forms.Application]::DoEvents()
        if(-not [Windows.Forms.SystemInformation]::HighContrast) {
            Assert ([DropdownProbe]::HasDarkFrame($form.Action.Handle)) 'Native light frame remains before the first dropdown opening'
            Assert ([DropdownProbe]::EraseLeavesColor($form.Action.Handle,[LocalHdrMenu.DialogTheme]::Surface)) 'Animation buffer erases to a light background'
        }
        $form.Action.Focus() | Out-Null
        [DropdownProbe]::Key($form.Action.Handle,40)
        Assert ($form.Action.SelectedIndex -eq 1) 'Arrow-key selection failed'
        $form.Action.DroppedDown=$true; [Windows.Forms.Application]::DoEvents()
        Assert $form.Action.DroppedDown 'Dropdown did not open'
        if(-not [Windows.Forms.SystemInformation]::HighContrast) {
            Assert ([DropdownProbe]::HasDarkFrame($form.Action.Handle)) 'Opening restored the native light frame'
            Assert ([DropdownProbe]::EraseLeavesColor($form.Action.Handle,[Drawing.Color]::White)) 'A visible dropdown erased its rows before repainting'
            Assert ([DropdownProbe]::HasRoundedCorners($form.Action.Handle)) "Popup corners are square at scale $scale"
        }
        $path=if($OutputDirectory) { Join-Path $OutputDirectory ('dropdown-'+[int]($scale*100)+'.png') }
        foreach($row in @(0,2,3,1,0)) {
            [DropdownProbe]::PointAt($form.Action.Handle,$row,$form.Action.ItemHeight,$false)
            [Windows.Forms.Application]::DoEvents()
            if(-not [Windows.Forms.SystemInformation]::HighContrast) {
                $checks=[DropdownProbe]::CheckedRows($form.Action.Handle,$form.Action.ItemHeight,[LocalHdrMenu.DialogTheme]::Accent,$path)
                Assert ($checks -eq (1 -shl 1)) "Hovering row $row moved the checkmark at scale $scale (row mask $checks)"
            }
        }
        [DropdownProbe]::Key($form.Action.Handle,27); [Windows.Forms.Application]::DoEvents()
        Assert (-not $form.Action.DroppedDown -and $form.Action.SelectedIndex -eq 1) 'Escape must keep the original selection after hover'
        $script:selectionChanges=0
        $form.Action.add_SelectedIndexChanged({$script:selectionChanges++})
        $form.Action.DroppedDown=$true
        [DropdownProbe]::Key($form.Action.Handle,35)
        Assert ($script:selectionChanges -eq 0 -and -not $form.Preset.Enabled) 'Keyboard preview applied an action before confirmation'
        [DropdownProbe]::Key($form.Action.Handle,27)
        Assert ($form.Action.SelectedIndex -eq 1 -and $script:selectionChanges -eq 0) 'Escape applied a keyboard preview'
        $form.Action.DroppedDown=$true
        [DropdownProbe]::Key($form.Action.Handle,35)
        [DropdownProbe]::Key($form.Action.Handle,13)
        Assert ($form.Preset.Enabled -and $script:selectionChanges -eq 1) 'Enter must apply the preview exactly once'
        $form.Action.SelectedIndex=1
        $form.Action.DroppedDown=$true; [Windows.Forms.Application]::DoEvents()
        [DropdownProbe]::PointAt($form.Action.Handle,3,$form.Action.ItemHeight,$true)
        Assert ($form.Preset.Enabled -and -not $form.Targets.Enabled) 'Preset action did not update dependent controls'
        $form.Action.SelectedIndex=0
        Assert (-not $form.Preset.Enabled -and $form.Targets.Enabled) 'HDR action did not update dependent controls'
        $form.Key.SelectedItem=[Windows.Forms.Keys]::H
        Assert ($form.Key.SelectedItem -eq [Windows.Forms.Keys]::H) 'Key value was not preserved'
        $form.Key.DroppedDown=$true; [Windows.Forms.Application]::DoEvents()
        [DropdownProbe]::Key($form.Key.Handle,35) # End scrolls a list longer than its viewport.
        [DropdownProbe]::Key($form.Key.Handle,13); [Windows.Forms.Application]::DoEvents()
        Assert ($form.Key.SelectedIndex -eq $form.Key.Items.Count-1) 'Long dropdown did not scroll and select its last item'
        $form.Key.DroppedDown=$true; [Windows.Forms.Application]::DoEvents()
        if(-not [Windows.Forms.SystemInformation]::HighContrast) {
            Assert ([DropdownProbe]::HasRoundedCorners($form.Key.Handle)) 'Reopened scrolling dropdown lost its rounded region'
        }
        [DropdownProbe]::Key($form.Key.Handle,27)
        Assert ($form.Action.ItemHeight -ge $form.Action.Font.Height+8) 'Dropdown rows clip scaled text'
    } finally { $form.Dispose() }
}
$form=[LocalHdrMenu.SdrBrightnessForm]::new('Example','QQ==',('A'*64),2500,$true)
try {
    $form.ShowInTaskbar=$false; $form.StartPosition='Manual'; $form.Location=[Drawing.Point]::new(-30000,-30000)
    $form.Show(); $form.Switching.SelectedIndex=2; $form.Switching.DroppedDown=$true
    [DropdownProbe]::PointAt($form.Switching.Handle,0,$form.Switching.ItemHeight,$false)
    $form.RefreshAvailability($true,$false,'')
    Assert ($form.NightLightSettings.Visible -and [LocalHdrMenu.MonitorBrightness]::Capture($form).Mode -eq 'NightLight') 'Hovering changed the displayed or autosaved switching mode'
} finally { $form.Dispose() }
'PASS: instant joined popups above and below the field, dark buffers, selection previews and commits, scrolling, and brightness mode during hover at 100-200% scale.'
