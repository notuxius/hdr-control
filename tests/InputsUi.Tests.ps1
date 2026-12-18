# Exercises local test windows only; no display changes or global input.
param([string]$OutputDirectory)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot
Add-Type -AssemblyName System.Windows.Forms,System.Drawing
Add-Type -Path @((Join-Path $repo 'TrayTheme.cs'),(Join-Path $repo 'ProfilesUi.cs')) -ReferencedAssemblies System.Windows.Forms,System.Drawing,UIAutomationProvider,UIAutomationTypes,WindowsBase
Add-Type @'
using System;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
public static class InputProbe {
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left,Top,Right,Bottom; }
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr window,int message,IntPtr wparam,IntPtr lparam);
    [DllImport("user32.dll",EntryPoint="SendMessageW")] static extern IntPtr ReadRect(IntPtr window,int message,IntPtr wparam,ref Rect rect);
    public static void Key(IntPtr window,int key) {
        SendMessage(window,0x100,(IntPtr)key,IntPtr.Zero);
        if(key==32) SendMessage(window,0x102,(IntPtr)key,IntPtr.Zero);
        SendMessage(window,0x101,(IntPtr)key,IntPtr.Zero);
    }
    public static void Mouse(IntPtr window,int message,int x,int y,int buttons) {
        SendMessage(window,message,(IntPtr)buttons,(IntPtr)((y<<16)|(x&0xffff)));
    }
    public static bool RowLabelStaysVisible(ListControl list, Rectangle row) {
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        using(var frame=new Bitmap(list.Width,row.Bottom))
        using(var g=Graphics.FromImage(frame)) {
            var draw=list.GetType().GetMethod("OnDrawItem",flags);
            var args=new object[]{new DrawItemEventArgs(g,list.Font,row,1,DrawItemState.Selected)};
            draw.Invoke(list,args);
            if(list is CheckedListBox) {
                if(!(bool)list.GetType().GetMethod("GetStyle",flags).Invoke(list,new object[]{ControlStyles.Opaque})) return false;
                var dc=g.GetHdc();
                try { SendMessage(list.Handle,0x14,dc,IntPtr.Zero); } // WM_ERASEBKGND on a focus cue change
                finally { g.ReleaseHdc(dc); }
            }
            // Inspect the previous label while the next label is being formatted.
            bool visible;
            ListControlConvertEventHandler inspect=delegate {
                for(int y=row.Top;y<row.Bottom;y++)
                    for(int x=row.Left+row.Height*2;x<row.Right-row.Height;x++)
                        if(frame.GetPixel(x,y).G>150) { visible=true; return; }
            };
            bool formatting=list.FormattingEnabled;
            list.FormattingEnabled=true;
            list.Format+=inspect;
            visible=false; // Subscribing also formats all items. Only count the repaint.
            try { draw.Invoke(list,args); }
            finally { list.Format-=inspect; list.FormattingEnabled=formatting; }
            return visible;
        }
    }
    public static bool PresetRowStaysVisible(ListBox list) {
        int index=list.SelectedIndex;
        var row=list.GetItemRectangle(index);
        using(var frame=new Bitmap(list.Width,list.Height))
        using(var g=Graphics.FromImage(frame)) {
            // Mark the old row and check it survives both erasure and the entire draw callback.
            g.Clear(Color.Magenta);
            var dc=g.GetHdc();
            try { SendMessage(list.Handle,0x14,dc,IntPtr.Zero); } // WM_ERASEBKGND
            finally { g.ReleaseHdc(dc); }
            int x=row.Width/2,y=row.Top+row.Height/2;
            bool intact=false;
            DrawItemEventHandler inspect=delegate { intact=frame.GetPixel(x,y).ToArgb()==Color.Magenta.ToArgb(); };
            list.DrawItem+=inspect;
            try {
                var draw=list.GetType().GetMethod("OnDrawItem",BindingFlags.Instance|BindingFlags.NonPublic);
                draw.Invoke(list,new object[]{new DrawItemEventArgs(g,list.Font,row,index,DrawItemState.Selected)});
            } finally { list.DrawItem-=inspect; }
            return intact && frame.GetPixel(x,y).ToArgb()!=Color.Magenta.ToArgb();
        }
    }
    public static void Drag(IntPtr window,double fraction) {
        var thumb=new Rect(); var channel=new Rect();
        ReadRect(window,0x419,IntPtr.Zero,ref thumb); ReadRect(window,0x41a,IntPtr.Zero,ref channel);
        int x=(thumb.Left+thumb.Right)/2,y=(thumb.Top+thumb.Bottom)/2;
        Mouse(window,0x201,x,y,1);
        x=channel.Left+(int)Math.Round(fraction*(channel.Right-channel.Left));
        Mouse(window,0x200,x,y,1); Mouse(window,0x202,x,y,0);
    }
    public static bool TrackSurvivesErase(IntPtr window,Bitmap frame,Color expected) {
        var thumb=new Rect(); var channel=new Rect();
        ReadRect(window,0x419,IntPtr.Zero,ref thumb); ReadRect(window,0x41a,IntPtr.Zero,ref channel);
        // The painted track is vertically centered in the control.
        int x=(channel.Left+thumb.Left)/2,y=(frame.Height-1)/2;
        if(frame.GetPixel(x,y).ToArgb()!=expected.ToArgb()) return false;
        using(var g=Graphics.FromImage(frame)) {
            var dc=g.GetHdc();
            try { SendMessage(window,0x14,dc,IntPtr.Zero); } // WM_ERASEBKGND
            finally { g.ReleaseHdc(dc); }
        }
        return frame.GetPixel(x,y).ToArgb()==expected.ToArgb();
    }
}
'@ -ReferencedAssemblies System.Drawing,System.Windows.Forms
[Windows.Forms.Application]::EnableVisualStyles()
function Assert($condition,$message) { if(-not $condition) { throw $message } }
function Assert-StepButtons($field) {
    $buttons=@($field.Controls | Where-Object { $_ -is [LocalHdrMenu.DialogButton] } | Sort-Object Left)
    Assert ($buttons.Count -eq 2 -and $buttons[0].StepGlyph -eq -1 -and $buttons[1].StepGlyph -eq 1) 'Expected minus then plus'
    Assert ($field.Editor.Right -le $buttons[0].Left -and $buttons[0].Right -eq $buttons[1].Left -and $buttons[1].Right -lt $field.Width) 'Step buttons must fit together beside the editor'
    if(-not [Windows.Forms.SystemInformation]::HighContrast) {
        foreach($button in $buttons) {
            $frame=[Drawing.Bitmap]::new($button.Width,$button.Height)
            try {
                $button.DrawToBitmap($frame,$button.ClientRectangle)
                $x=$button.Width -shr 1; $y=$button.Height -shr 1
                $fill=$field.BackColor.ToArgb()
                Assert ($frame.GetPixel(0,$y).ToArgb() -eq $fill -and $frame.GetPixel($x,2).ToArgb() -eq $fill) 'Idle step buttons must blend into the field without an inner border'
                Assert ($frame.GetPixel($x,$y).ToArgb() -ne $fill) 'Step symbol missing at button center'
            } finally { $frame.Dispose() }
        }
    }
    $before=$field.Value
    $buttons[1].PerformClick()
    Assert ($field.Value -ne $before) 'Plus button did not change the value'
    $buttons[0].PerformClick()
    Assert ($field.Value -eq $before) 'Minus button did not reverse the change'
}
function Get-BrightnessSteps($slider) {
    $steps=@($slider.Parent.Controls | Where-Object { $_ -is [LocalHdrMenu.DialogButton] -and $_.StepGlyph } | Sort-Object Left)
    Assert ($steps.Count -eq 2 -and $steps[0].StepGlyph -eq -1 -and $steps[1].StepGlyph -eq 1) 'Missing brightness step buttons'
    Assert ($steps[0].Right -le $slider.Left -and $steps[1].Left -ge $slider.Right) "$($slider.AccessibleName) buttons overlap the slider at scale $scale ($($steps[0].Bounds), $($slider.Bounds), $($steps[1].Bounds))"
    return $steps
}
function Show-TestWindow($form,$scale) {
    $form.ShowInTaskbar=$false; $form.StartPosition='Manual'; $form.Location=[Drawing.Point]::new(-30000,-30000)
    $form.Scale([Drawing.SizeF]::new($scale,$scale)); $form.Font=[Drawing.Font]::new('Segoe UI',[single](10*$scale))
    $form.Show(); [Windows.Forms.Application]::DoEvents()
}
function Snapshot($form,$name) {
    if(-not $OutputDirectory) { return }
    [Windows.Forms.Application]::DoEvents()
    $bitmap=[Drawing.Bitmap]::new($form.Width,$form.Height)
    try {
        $form.DrawToBitmap($bitmap,[Drawing.Rectangle]::new(0,0,$form.Width,$form.Height))
        $bitmap.Save((Join-Path $OutputDirectory ($name+'.png')),[Drawing.Imaging.ImageFormat]::Png)
    } finally { $bitmap.Dispose() }
}
if($OutputDirectory) { [void][IO.Directory]::CreateDirectory($OutputDirectory) }
foreach($scale in @(1.0,1.25,1.5,2.0)) {
    $brightness=[LocalHdrMenu.SdrBrightnessForm]::new('Example HDR monitor','QQ==',('A'*64),2500,$false)
    $shortcut=[LocalHdrMenu.ShortcutForm]::new()
    $preset=[LocalHdrMenu.PresetForm]::new()
    $game=[LocalHdrMenu.GameRuleForm]::new()
    try {
        Show-TestWindow $game $scale
        $game.Executable.Text='ExampleGame.exe'
        Assert ($game.Executable.Editor.Text -eq 'ExampleGame.exe') 'Executable field did not load saved text'
        $browse=@($game.Controls | Where-Object Text -eq 'Browse...' | Sort-Object Top)
        Assert ($browse.Count -eq 2 -and $browse[0].AccessibleName -match 'watch' -and $browse[1].AccessibleName -match 'launch') 'Watch and launch need distinct Browse buttons'
        $fields=@($game.Executable,$game.LaunchPath)
        for($i=0;$i -lt $fields.Count;$i++) {
            $field=$fields[$i]; $button=$browse[$i]
            Assert ($button.Top -eq $field.Top -and $button.Left -gt $field.Right -and $button.Right -le $game.ClientSize.Width) "Browse button misplaced at scale $scale"
            [void]$field.Editor.Focus()
            [void]$game.SelectNextControl($field.Editor,$true,$true,$true,$false)
            Assert $button.Focused "Tab should reach Browse after $($field.AccessibleName)"
        }
        $game.Arguments.Editor.Text='--fullscreen --profile "HDR"'
        Assert ($game.Arguments.Text -eq '--fullscreen --profile "HDR"') 'Launch arguments changed during editing'
        $game.StartDelay.Value=10
        [void]$game.StartDelay.Editor.Focus()
        [InputProbe]::Key($game.StartDelay.Editor.Handle,38)
        Assert ($game.StartDelay.Value -eq 11) 'Up arrow did not increment the game delay'
        $game.StartDelay.Editor.Text='300'
        $game.StartDelay.Step(1)
        Assert ($game.StartDelay.Value -eq 300) 'Game delay exceeded its upper limit'
        $game.ExitDelay.Value=1; $game.ExitDelay.Step(-1); $game.ExitDelay.Step(-1)
        Assert ($game.ExitDelay.Value -eq 0) 'Exit delay must support immediate restoration and stop at zero'
        $game.ExitDelay.Editor.Text='invalid'
        Assert ($game.ExitDelay.Value -eq 0 -and $game.ExitDelay.Editor.Text -eq '0') 'Invalid delay text was not restored'
        $game.StartDelay.Editor.Text='12'; $game.StartDelay.Step(1)
        Assert ($game.StartDelay.Value -eq 13) 'Stepper ignored the typed delay'
        Assert-StepButtons $game.StartDelay
        Assert-StepButtons $game.ExitDelay
        Snapshot $game ('game-controls-'+[int]($scale*100))
        $brightness.RefreshAvailability($true,$false,'Changes save automatically.')
        Show-TestWindow $brightness $scale
        $slider=$brightness.Slider
        $steps=Get-BrightnessSteps $slider
        $steps[0].PerformClick()
        Assert ($slider.Value -eq 29 -and $brightness.SelectedLevel -eq 2450) 'Manual minus should lower brightness by one point'
        $steps[1].PerformClick()
        Assert ($slider.Value -eq 30 -and $brightness.SelectedLevel -eq 2500) 'Manual plus should restore brightness'
        [void]$slider.Focus()
        [InputProbe]::Key($slider.Handle,39)
        Assert ($slider.Value -eq 31 -and $brightness.SelectedLevel -eq 2550 -and $brightness.LevelEdited) 'Arrow-key brightness mapping failed'
        [InputProbe]::Key($slider.Handle,35)
        Assert ($slider.Value -eq 100 -and $brightness.SelectedLevel -eq 6000) 'End must reach maximum brightness'
        [InputProbe]::Key($slider.Handle,36)
        Assert ($slider.Value -eq 0 -and $brightness.SelectedLevel -eq 1000) 'Home must reach minimum brightness'
        [InputProbe]::Key($slider.Handle,34)
        Assert ($slider.Value -eq 10) 'Page Down must use the configured large step'
        [InputProbe]::Drag($slider.Handle,0.8)
        Assert ([Math]::Abs($slider.Value-80) -le 1) 'Dragging the visible thumb did not reach the expected value'
        if(-not [Windows.Forms.SystemInformation]::HighContrast) {
            $frame=[Drawing.Bitmap]::new($slider.Width,$slider.Height)
            try {
                foreach($busy in @($false,$true)) {
                    $brightness.RefreshAvailability($true,$busy,'')
                    $slider.DrawToBitmap($frame,$slider.ClientRectangle)
                    $fill=if($busy) { [LocalHdrMenu.DialogTheme]::Muted } else { [LocalHdrMenu.DialogTheme]::Accent }
                    Assert ([InputProbe]::TrackSurvivesErase($slider.Handle,$frame,$fill)) "Slider track disappeared during repaint (busy=$busy, scale=$scale)"
                }
                $brightness.RefreshAvailability($true,$false,'Changes save automatically.')
            } finally { $frame.Dispose() }
        }
        [void]$brightness.Restore.Focus()
        [InputProbe]::Key($brightness.Restore.Handle,32)
        Assert $brightness.Restore.Checked 'Space did not toggle restore checkbox'
        Snapshot $brightness ('brightness-checked-'+[int]($scale*100))
        $brightness.RefreshAvailability($false,$true,'Waiting for the current operation to finish.')
        Assert (-not $slider.Enabled -and -not $brightness.Restore.Enabled) 'Busy controls must be disabled'
        Assert (-not $steps[0].Enabled -and -not $steps[1].Enabled) 'Busy brightness controls still allow stepping'
        Snapshot $brightness ('brightness-disabled-'+[int]($scale*100))
        $brightness.RefreshAvailability($true,$false,'Changes save automatically.')
        $brightness.LoadSettings(3000,1750,'Schedule',480,1080,$false)
        $daySteps=Get-BrightnessSteps $brightness.DaySlider
        $nightSteps=Get-BrightnessSteps $brightness.NightSlider
        $daySteps[1].PerformClick(); $nightSteps[0].PerformClick()
        Assert ($brightness.DayLevel -eq 3050 -and $brightness.NightLevel -eq 1700) 'Day and Night buttons should step independently'
        $brightness.RefreshAvailability($true,$true,'')
        Assert (-not ($daySteps + $nightSteps | Where-Object Enabled)) 'Busy schedule still allows stepping'
        $brightness.RefreshAvailability($true,$false,'')
        Assert-StepButtons $brightness.DayStart
        Assert-StepButtons $brightness.NightStart
        $time=$brightness.DayStart
        [void]$time.Editor.Focus(); $time.Editor.Select(0,2)
        [InputProbe]::Key($time.Editor.Handle,38)
        Assert ($time.Value.Hour -eq 9 -and $time.Value.Minute -eq 0) 'Up arrow must increment the selected hour'
        $time.Value=[DateTime]'2026-11-01T23:59:00'; $time.Editor.Select(3,2)
        [InputProbe]::Key($time.Editor.Handle,38)
        Assert ($time.Value.Hour -eq 0 -and $time.Value.Minute -eq 0) 'Minute increment must wrap midnight'
        [InputProbe]::Key($time.Editor.Handle,40)
        Assert ($time.Value.Hour -eq 23 -and $time.Value.Minute -eq 59) 'Minute decrement must wrap midnight'
        $time.Value=[DateTime]'2026-11-01T08:00:00'
        Snapshot $brightness ('brightness-schedule-'+[int]($scale*100))

        $shortcut.AddTarget(('A'*64),'Main OLED',$true); $shortcut.AddTarget(('B'*64),'Second display',$false)
        Show-TestWindow $shortcut $scale
        [void]$shortcut.Ctrl.Focus(); [InputProbe]::Key($shortcut.Ctrl.Handle,32)
        Assert ($shortcut.Modifiers -eq 2) 'Modern Ctrl checkbox changed the modifier mapping'
        [void]$shortcut.Targets.Focus(); $shortcut.Targets.SelectedIndex=1
        [InputProbe]::Key($shortcut.Targets.Handle,32)
        Assert (@($shortcut.SelectedTargets()).Count -eq 2) 'Space did not toggle the selected monitor'
        if(-not [Windows.Forms.SystemInformation]::HighContrast) {
            $second=$shortcut.Targets.GetItemRectangle(1)
            [InputProbe]::Mouse($shortcut.Targets.Handle,0x200,15,($second.Top+10),0)
            Assert ([InputProbe]::RowLabelStaysVisible($shortcut.Targets,$second)) "Monitor text vanished during repaint at scale $scale"
            $action=$shortcut.Action
            $preview=[Drawing.Rectangle]::new(0,$action.ItemHeight,$action.Width,$action.ItemHeight)
            Assert ([InputProbe]::RowLabelStaysVisible($action,$preview)) "Dropdown text vanished during preview at scale $scale"
        }
        $row=$shortcut.Targets.GetItemRectangle(0)
        [InputProbe]::Mouse($shortcut.Targets.Handle,0x201,15,[int]($row.Top+$row.Height/2),1)
        [InputProbe]::Mouse($shortcut.Targets.Handle,0x202,15,[int]($row.Top+$row.Height/2),0)
        Assert (@($shortcut.SelectedTargets()).Count -eq 1 -and $shortcut.SelectedTargets()[0] -eq ('B'*64)) 'Monitor row click changed the wrong target'
        Snapshot $shortcut ('shortcut-'+[int]($scale*100))

        $preset.PresetName.Text='Gaming'
        $preset.AddDisplay(('A'*64),'Main OLED',$true,$true,2761,2250,$true)
        Show-TestWindow $preset $scale
        $list=$preset.Displays
        Assert (-not $preset.SetAll.Visible -and $list.SelectedItem.Level -eq 2761) 'One monitor should keep its exact saved level and hide Set all'
        $preset.AddDisplay(('B'*64),'External monitor',$false,$false,$null,$null,$false)
        $steps=Get-BrightnessSteps $preset.Slider
        $steps[1].PerformClick()
        Assert ($list.SelectedItem.Level -eq 2811) 'Preset step rounded a fractional level'
        $steps[0].PerformClick()
        [void]$list.Focus()
        [InputProbe]::Key($list.Handle,40)
        Assert ($list.SelectedIndex -eq 1 -and $preset.LeaveUnchanged.Checked -and -not $preset.Slider.Visible) 'Selecting a skipped display must hide brightness'
        [void]$preset.PresetName.Editor.Focus()
        Assert ([InputProbe]::PresetRowStaysVisible($list)) "Preset monitor row flashed on focus change at scale $scale"
        $preset.HdrOff.PerformClick()
        Assert ([InputProbe]::PresetRowStaysVisible($list)) "Preset monitor row flashed on HDR change at scale $scale"
        Assert ($list.SelectedItem.Included -and -not $list.SelectedItem.Enabled -and $null -eq $list.SelectedItem.Level) 'HDR off should include the display without brightness'
        $preset.HdrOn.PerformClick()
        Assert ($preset.Slider.Visible -and -not $preset.KeepCurrent.Visible -and $null -eq $list.SelectedItem.Level) 'HDR on should leave an unspecified brightness unchanged'
        $steps[0].PerformClick()
        Assert ($preset.Percent.Text -eq '49' -and $preset.KeepCurrent.Visible) 'With no current level, stepping should start at the midpoint'
        $preset.Percent.Text='101'
        Assert (-not $preset.AcceptButton.Enabled) 'Out-of-range brightness can be saved'
        $preset.Percent.Text='100'; $steps[1].PerformClick()
        Assert ($list.SelectedItem.Level -eq 6000 -and $preset.Slider.Value -eq 100) 'Preset upper limit failed'
        $preset.Percent.Text='0'; $steps[0].PerformClick()
        Assert ($list.SelectedItem.Level -eq 1000 -and $preset.Slider.Value -eq 0) 'Zero brightness must be distinct from keeping the current level'
        $preset.LeaveUnchanged.PerformClick()
        $list.SelectedIndex=0
        Assert ($list.SelectedItem.Level -eq 2761 -and $preset.HdrOn.Checked) 'Switching monitors changed the first override'
        $preset.HdrOff.PerformClick()
        Assert ($null -eq $list.SelectedItem.Level -and -not $preset.Slider.Visible) 'HDR off retained an active brightness override'
        $preset.HdrOn.PerformClick()
        $preset.KeepCurrent.PerformClick()
        Assert ($null -eq $list.SelectedItem.Level -and $preset.AcceptButton.Enabled) 'Keep current did not clear the override'
        $steps[1].PerformClick()
        Assert ($list.SelectedItem.Level -eq 2300) 'Stepping without an override should start at the current brightness'
        [void]$preset.Percent.Editor.Focus()
        [InputProbe]::Key($preset.Percent.Editor.Handle,40)
        Assert ($list.SelectedItem.Level -eq 2250) 'Down arrow in the percentage field should subtract one point'
        $preset.Slider.Value=35
        Assert ($preset.Percent.Text -eq '35' -and $list.SelectedItem.Level -eq 2750) 'Moving the preset slider did not update the percentage'
        Snapshot $preset ('preset-'+[int]($scale*100))
        $menu=$preset.GetType().GetField('menu',[Reflection.BindingFlags]'Instance,NonPublic').GetValue($preset)
        $menu.Items[0].PerformClick()
        Assert (-not $preset.AcceptButton.Enabled -and -not $list.Items[0].Included -and -not $list.Items[1].Included) 'An empty preset must not be saved'
        $menu.Items[1].PerformClick()
        Assert ($preset.HdrOff.Checked -and $list.Items[1].Included -and $null -eq $list.Items[0].Level) 'Set all off did not clear brightness for saving'
        $menu.Items[2].PerformClick()
        Assert ($preset.HdrOn.Checked -and $list.Items[0].Level -eq 2750 -and $list.Items[1].Level -eq 1000) 'Set all on lost individual brightness choices'
    } finally { $brightness.Dispose(); $shortcut.Dispose(); $preset.Dispose(); $game.Dispose() }
}
'PASS: slider dragging, brightness steps, monitor details, bulk actions and preset levels at 100-200% scale.'
