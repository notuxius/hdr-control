param([string]$OutputDirectory)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot
Add-Type -AssemblyName System.Windows.Forms,System.Drawing
Add-Type -Path @((Join-Path $repo 'TrayTheme.cs'),(Join-Path $repo 'ProfilesUi.cs')) -ReferencedAssemblies System.Windows.Forms,System.Drawing,UIAutomationProvider,UIAutomationTypes,WindowsBase
$source=[IO.File]::ReadAllText((Join-Path $repo 'HdrSdrMenu.ps1'))
$native=[regex]::Match($source,"(?s)Add-Type -TypeDefinition @'\r?\n(.*?)\r?\n'@").Groups[1].Value
Add-Type -TypeDefinition $native
Add-Type -ReferencedAssemblies System.Windows.Forms,System.Drawing -TypeDefinition @'
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
public static class OverlayProbe {
    [DllImport("user32")] static extern bool GetLayeredWindowAttributes(IntPtr hwnd,out int key,out byte alpha,out int flags);
    public static byte Opacity(IntPtr hwnd) {
        int key,flags; byte alpha;
        if(!GetLayeredWindowAttributes(hwnd,out key,out alpha,out flags) || (flags&2)==0)
            throw new Exception("Save overlay has no layered opacity");
        return alpha;
    }
}
public sealed class RepaintDuringMove : NativeWindow {
    [DllImport("user32")] static extern bool RedrawWindow(IntPtr window,IntPtr rect,IntPtr region,uint flags);
    [DllImport("user32")] public static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr window,out Rect bounds);
    [DllImport("user32")] static extern int GetWindowLong(IntPtr window,int index);
    [DllImport("user32")] static extern IntPtr GetParent(IntPtr window);
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left,Top,Right,Bottom; }
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr window,int attribute,out int value,int size);
    public static bool Hidden(IntPtr window) {
        int value;
        if(DwmGetWindowAttribute(window,14,out value,4)<0) throw new Exception("Cannot query window cloak");
        return value!=0;
    }
    public static bool CoversWindow(IntPtr window,Form owner) {
        Rect bounds;
        var client=owner.RectangleToScreen(owner.ClientRectangle);
        const int styles=0x080800a0; // NOACTIVATE | LAYERED | TOOLWINDOW | TRANSPARENT
        return GetParent(window)==IntPtr.Zero && (GetWindowLong(window,-16)&0x40000000)==0 &&
            IsWindowVisible(window) && !Hidden(window) && Hidden(owner.Handle) &&
            GetWindowRect(window,out bounds) && (GetWindowLong(window,-20)&styles)==styles &&
            Rectangle.FromLTRB(bounds.Left,bounds.Top,bounds.Right,bounds.Bottom)==
                Rectangle.FromLTRB(client.Left,owner.Top,client.Right,client.Bottom);
    }
    public int Requests;
    protected override void WndProc(ref Message m) {
        base.WndProc(ref m);
        // Force a repaint before Windows commits the new origin.
        if(m.Msg==0x83 && m.WParam!=IntPtr.Zero && RedrawWindow(Handle,IntPtr.Zero,IntPtr.Zero,0x0185))
            Requests++;
    }
}
public sealed class ResizeProbe : NativeWindow {
    [DllImport("user32")] public static extern IntPtr SendMessage(IntPtr window,int message,IntPtr wParam,IntPtr lParam);
    public Control Content;
    public Point WindowLocation;
    public Size FrameSize;
    public int Prints;
    protected override void WndProc(ref Message m) {
        if(m.Msg==0x317) { // WM_PRINT into the next frame
            Prints++;
            WindowLocation=Content.TopLevelControl.Location;
            FrameSize=Content.Size;
        }
        base.WndProc(ref m);
    }
}
'@
function Assert($Condition,[string]$Message) { if (-not $Condition) { throw $Message } }
function Check-PanelBounds($Parent,$Scale) {
    foreach ($child in $Parent.Controls) {
        if (-not $child.Visible) { continue }
        if ($Parent -isnot [Windows.Forms.ScrollableControl] -or -not $Parent.AutoScroll) {
            Assert ($child.Right -le $Parent.ClientSize.Width+2 -and $child.Bottom -le $Parent.ClientSize.Height+2) ("{0} '{1}' {2} outside {3} {4} at scale {5}" -f $child.GetType().Name,$child.Text,$child.Bounds,$Parent.GetType().Name,$Parent.ClientSize,$Scale)
        }
        if ($child -is [Windows.Forms.Panel]) { Check-PanelBounds $child $Scale }
    }
}
function Check-BrightnessLayout($Editor,$Scale) {
    $field=$Editor.Switching
    $card=$field.Parent
    $title=$card.Controls | Where-Object Text -eq 'Switching'
    $pad=$title.Left
    $day=$Editor.DayStart
    $night=$Editor.NightStart
    Assert ($pad -gt 0 -and $card.ClientSize.Width-$field.Right -eq $pad -and $title.Right -lt $field.Left) "Uneven Switching header at scale $Scale ($($card.Width)px card)"
    Assert ([Math]::Abs(($title.Top+$title.Bottom)-($field.Top+$field.Bottom)) -le 1 -and $field.Bottom -lt $day.Top) "Misaligned Switching header at scale $Scale"
    Assert ($day.Left -eq $pad -and $night.Right -eq $field.Right -and $night.Left-$day.Right -eq $pad -and [Math]::Abs($night.Width-$day.Width) -le 1) "Uneven time columns at scale $Scale"
    foreach ($label in $card.Controls | Where-Object { $_ -is [Windows.Forms.Label] -and $_.Visible -and $_.Top -gt $day.Bottom }) {
        Assert ($label.Left -eq $pad -and $label.Right -eq $field.Right) "Misaligned Switching hint at scale $Scale"
        if ($label -ne $Editor.LocationStatus) { $hint=$label }
    }
    $last=if ($Editor.RefreshLocation.Visible) { $Editor.RefreshLocation } else { $hint }
    Assert ($card.ClientSize.Height-$last.Bottom -eq $field.Top) "Uneven vertical Switching margins in $($Editor.SwitchingMode) at scale $Scale"
    if ($hint.PreferredWidth -le $hint.Width) {
        Assert ($hint.Height -eq $hint.Font.Height) "Single-line Switching hint reserves extra space at scale $Scale"
    } else {
        Assert ($hint.Height -gt $hint.Font.Height) "Wrapped Switching hint is clipped at scale $Scale"
    }
    if ($Editor.RefreshLocation.Visible) {
        Assert ($hint.Bottom -lt $Editor.LocationStatus.Top -and $Editor.LocationStatus.Bottom -lt $last.Top) "Overlapping location details at scale $Scale"
        Assert ($Editor.RefreshLocation.Left -eq $day.Left -and $Editor.RefreshLocation.Width -eq $day.Width -and $Editor.LocationSettings.Left -eq $night.Left -and $Editor.LocationSettings.Width -eq $night.Width) "Misaligned location buttons at scale $Scale"
    }
    if ($Editor.TopLevel -and $Editor.NightLightSettings.Visible) {
        Assert ($Editor.Calibrate.Right -lt $Editor.NightLightSettings.Left -and $Editor.NightLightSettings.Right -eq $card.Width) "Misaligned shortcut pair at scale $Scale"
    } else {
        Assert ($Editor.Calibrate.Width -eq $card.Width -and $Editor.HdrSettings.Width -eq $card.Width) "Shortcuts must span the card width at scale $Scale"
    }
    foreach ($slider in $Editor.DaySlider,$Editor.NightSlider) {
        if (!$slider.Visible) { continue }
        $period=$slider.Parent
        $number=$period.Controls | Where-Object Text -Like '*%'
        Assert ($number.Left -eq $period.ClientSize.Width-$number.Right -and $slider.Left -eq $period.ClientSize.Width-$slider.Right) "Uneven margins in $($slider.AccessibleName) at scale $Scale"
    }
}
Assert ([Runtime.InteropServices.Marshal]::SizeOf([type][LocalHdrMenu.Header]) -eq 20) 'Unexpected native header size'
Assert ([Runtime.InteropServices.Marshal]::SizeOf([type][LocalHdrMenu.SdrLevel]) -eq 24) 'Unexpected white-level query size'
Assert ([Runtime.InteropServices.Marshal]::SizeOf([type][LocalHdrMenu.SetSdrLevel]) -eq 28) 'Unexpected white-level write size'
Assert ([Runtime.InteropServices.Marshal]::OffsetOf([type][LocalHdrMenu.SetSdrLevel],'FinalValue').ToInt32() -eq 24) 'Unexpected final-value flag offset'
Assert ([Runtime.InteropServices.Marshal]::OffsetOf([type][LocalHdrMenu.PathInfo],'Source').ToInt32() -eq 8) 'Unexpected display source ID offset'
[Windows.Forms.Application]::EnableVisualStyles()
# Seed a temporary in-process location; rendering must not request real location.
$locationType=[type][LocalHdrMenu.BrightnessLocation]
$privateStatic=[Reflection.BindingFlags]'NonPublic,Static'
$locationType.GetField('nextRead',$privateStatic).SetValue($null,[DateTime]::MaxValue)
$locationType.GetField('fix',$privateStatic).SetValue($null,[LocalHdrMenu.BrightnessLocationFix]::new(50.45,30.52,[DateTime]::UtcNow))
if ($OutputDirectory) { [void][IO.Directory]::CreateDirectory($OutputDirectory) }
foreach($scale in @(1.0,1.25,1.5,2.0)) {
    $form=[LocalHdrMenu.SdrBrightnessForm]::new('Example HDR monitor','QQ==',('A'*64),2500,$false)
    try {
        $form.RefreshAvailability($true,$false,'Current Windows level: 30%. Changes save automatically.')
        $form.CreateControl()
        $form.Scale([Drawing.SizeF]::new($scale,$scale))
        $form.Font=[Drawing.Font]::new('Segoe UI',[single](10*$scale))
        $form.PerformLayout()
        $form.ShowInTaskbar=$false
        $form.StartPosition=[Windows.Forms.FormStartPosition]::Manual
        $form.Location=[Drawing.Point]::new(-30000,-30000)
        $form.Show()
        [Windows.Forms.Application]::DoEvents()
        Check-PanelBounds $form $scale
        Check-BrightnessLayout $form $scale
        Assert ($form.Footer.Dock -eq 'Bottom' -and $form.Footer.Controls.Count -eq 1 -and $form.Footer.Controls[0].Text -eq 'Close') 'The brightness footer should contain only Close'
        # Windows can cap the scaled form height to the monitor height.
        if ($form.ClientSize.Height -ge [Math]::Floor(906*$scale)) {
            Assert (-not $form.Body.VerticalScroll.Visible -and -not $form.Body.HorizontalScroll.Visible) 'Brightness settings should fit without scrollbars'
            foreach ($control in $form.Body.Controls) {
                Assert ($control.Bottom -le $form.Body.ClientSize.Height -and $control.Right -le $form.Body.ClientSize.Width) 'Brightness settings must fit in the body'
            }
        } else {
            Assert $form.Body.AutoScroll 'Settings must stay reachable when Windows limits the window height'
        }
        Assert ($form.Slider.Minimum -eq 0 -and $form.Slider.Maximum -eq 100) 'Slider range changed'
        Assert ([Math]::Abs($form.DayStart.Editor.Font.Size-16*$scale) -lt 0.1) 'Time text must scale with display size'
        Assert (-not $form.Restore.Checked) 'Restore must default to off'
        Assert (-not $form.NightLightSettings.Visible) 'Manual mode must hide Night Light settings'
        $form.LoadSettings(2033,3500,'NightLight',480,1080,$false)
        Assert $form.NightLightSettings.Visible 'Loading Night Light mode must show its settings button'
        Check-BrightnessLayout $form $scale
        Assert ($form.DayLevel -eq 2033 -and $form.NightLevel -eq 3500) 'Loading settings must retain precise levels'
        Assert ($form.SwitchingMode -eq 'NightLight' -and $form.DaySlider.Enabled -and -not $form.Slider.Enabled -and $form.DaySlider.Visible -and -not $form.Slider.Visible) 'Scheduled UI availability is incorrect'
        Assert ($form.Calibrate.Text -match 'Calibration' -and $form.NightLightSettings.Text -match 'Night Light') 'Settings shortcuts missing'
        $form.RefreshAvailability($true,$true,'Waiting for display change...')
        Assert (-not $form.DaySlider.Enabled -and -not $form.Switching.Enabled -and -not $form.Enforce.Enabled) 'Busy panel still allows edits'
        Assert ($form.Status.Text -ceq 'Waiting for display change...') "Missing availability text at scale $scale"
        $size=[Windows.Forms.TextRenderer]::MeasureText($form.Status.Text,$form.Status.Font)
        Assert ($form.Status.Width -ge $size.Width -and $form.Status.Height -ge $size.Height) "Availability text clipped at scale $scale"
        $form.RefreshAvailability($true,$false,'Current Windows level: 30%. Changes save automatically.')
        $form.Runtime.Text='Saved mode: Day | Windows Night Light'
        if ($OutputDirectory) {
            $form.LoadSettings(3000,1750,'NightLight',480,1080,$false)
            # Native child controls are created only when the form becomes visible.
            # Keep this test window off screen and out of the taskbar.
            $form.ShowInTaskbar=$false
            $form.StartPosition=[Windows.Forms.FormStartPosition]::Manual
            $form.Location=[Drawing.Point]::new(-30000,-30000)
            $form.Show()
            [Windows.Forms.Application]::DoEvents()
            $bitmap=[Drawing.Bitmap]::new($form.Width,$form.Height)
            try {
                $form.DrawToBitmap($bitmap,[Drawing.Rectangle]::new(0,0,$form.Width,$form.Height))
                $bitmap.Save((Join-Path $OutputDirectory ('brightness-'+[int]($scale*100)+'.png')),[Drawing.Imaging.ImageFormat]::Png)
            } finally { $bitmap.Dispose() }
        }
        $originalHeight=$form.Switching.Parent.Height
        $form.LoadSettings(3000,1750,'SunriseSunset',480,1080,$false)
        $form.Runtime.Text='Saved mode: Day | Sunrise / sunset (Windows location)'
        $form.RefreshLocationStatus()
        [Windows.Forms.Application]::DoEvents()
        Check-PanelBounds $form $scale
        Check-BrightnessLayout $form $scale
        Assert ($form.SwitchingMode -eq 'SunriseSunset' -and $form.LocationSettings.Visible -and $form.RefreshLocation.Visible) 'Location mode controls missing'
        Assert ($form.LocationStatus.Text -match 'sunrise.*sunset' -and $form.DayStart.Enabled) 'Solar preview or editable fallback missing'
        if ($OutputDirectory) {
            $bitmap=[Drawing.Bitmap]::new($form.Width,$form.Height)
            try {
                $form.DrawToBitmap($bitmap,[Drawing.Rectangle]::new(0,0,$form.Width,$form.Height))
                $bitmap.Save((Join-Path $OutputDirectory ('brightness-location-'+[int]($scale*100)+'.png')),[Drawing.Imaging.ImageFormat]::Png)
            } finally { $bitmap.Dispose() }
        }
        $form.LoadSettings(3000,1750,'Schedule',480,1080,$false)
        Assert ($form.Switching.Parent.Height -eq $originalHeight -and -not $form.LocationSettings.Visible) 'Switching away from location mode must restore compact layout'
    } finally { $form.Dispose() }

    $settings=[LocalHdrMenu.SettingsForm]::new()
    try {
        $display=[LocalHdrMenu.MonitorBrightness]@{Name='Example HDR monitor'; DisplayId='QQ=='; Level=6000; CurrentLevel=6000; DayStart=480; NightStart=1080}
        $settings.SetDisplays(@($display))
        $settings.Scale([Drawing.SizeF]::new($scale,$scale))
        $settings.ShowInTaskbar=$false
        $settings.StartPosition='Manual'
        $settings.Location=[Drawing.Point]::new(-30000,-30000)
        $initialHeight=$settings.Height
        $settings.Show()
        $workHeight=[Windows.Forms.Screen]::FromControl($settings).WorkingArea.Height
        $expectedHeight=[Math]::Max($settings.MinimumSize.Height,[Math]::Min($initialHeight,$workHeight))
        Assert ($settings.Height -eq $expectedHeight) "Settings opened at height $($settings.Height), expected $expectedHeight at scale $scale"
        $close=$settings.CancelButton
        if($scale -eq 1) {
            # Finish the initial reveal offscreen before testing interactive resizing.
            [Windows.Forms.Application]::DoEvents()
            $settings.Refresh()
            $bounds=$settings.Bounds
            $closeBounds=$close.RectangleToScreen($close.ClientRectangle)
            $probe=[ResizeProbe]::new()
            $probe.Content=$settings.Sections.Parent
            $initialSize=$probe.Content.Size
            $repaint=[RepaintDuringMove]::new()
            $layer=$settings.GetType().GetField('resizeLayer','Instance,NonPublic').GetValue($settings)
            $probe.AssignHandle($settings.Brightness.Body.Handle)
            [void][ResizeProbe]::SendMessage($settings.Handle,0x231,[IntPtr]0,[IntPtr]0) # WM_ENTERSIZEMOVE
            try {
                $repaint.AssignHandle($settings.Handle)
                $steps=@([Drawing.Size]::new(240,0),[Drawing.Size]::new(120,0),
                         [Drawing.Size]::new(120,112),[Drawing.Size]::new(120,120),
                         [Drawing.Size]::new(120,60),[Drawing.Size]::Empty)
                foreach($delta in $steps) {
                    $repaint.Requests=0
                    $probe.Prints=0
                    $settings.SetBounds($bounds.Left-$delta.Width,$bounds.Top-$delta.Height,$bounds.Width+$delta.Width,$bounds.Height+$delta.Height)
                    Assert ($repaint.Requests -gt 0) 'The test did not exercise a repaint before the window moved'
                    Assert ($probe.Prints -gt 0 -and $probe.WindowLocation -eq $settings.Location) 'The live frame was not redrawn at the new window position'
                    Assert ($probe.FrameSize -eq [Drawing.Size]::Add($initialSize,$delta)) 'The live brightness frame used stale dimensions'
                    Assert ([RepaintDuringMove]::CoversWindow($layer.Handle,$settings)) 'The title bar and client must be presented as one window during a drag'
                    Assert ([RepaintDuringMove]::IsWindowVisible($probe.Content.Handle) -and [RepaintDuringMove]::IsWindowVisible($close.Handle)) 'A resize left the page or footer unable to paint'
                    Assert ($close.RectangleToScreen($close.ClientRectangle) -eq $closeBounds) 'Dragging the top or left edge moved the Close button'
                }
            } finally {
                $repaint.ReleaseHandle()
                [void][ResizeProbe]::SendMessage($settings.Handle,0x232,[IntPtr]0,[IntPtr]0) # WM_EXITSIZEMOVE
                $probe.ReleaseHandle()
            }
            Assert ($layer.Handle -eq [IntPtr]::Zero -and -not [RepaintDuringMove]::Hidden($settings.Handle)) 'The live frame did not return control to Settings after the drag'
        }
        $closeBounds=$close.RectangleToScreen($close.ClientRectangle)
        for($i=0;$i -lt $settings.Sections.TabPages.Count;$i++) {
            $settings.Sections.SelectedIndex=$i
            [Windows.Forms.Application]::DoEvents()
            $page=$settings.Sections.TabPages[$i]
            $header=if($i -eq 0) { $settings.DisplayPicker.Parent } elseif($i -eq 1) { $settings.Games } else { $settings.Profiles }
            $title=$header.Controls | Where-Object { $_ -is [Windows.Forms.Label] -and $_.Text -eq $page.Text }
            $caption=$header.Controls | Where-Object { $_ -is [Windows.Forms.Label] -and $_.Tag -eq 'muted' } | Sort-Object Top | Select-Object -First 1
            Assert ($title -and $caption) "Missing title or description on $($page.Text)"
            $right=$caption.Right
            if($header -eq $settings.Profiles) {
                Assert (!$header.AddPresetButton.Visible -and !$header.AddShortcutButton.Visible) "Unexpected Add button on Automation and monitors at scale $scale"
                Assert ($right -lt $header.AddPresetButton.Left -and $header.AddPresetButton.Bounds -eq $header.AddShortcutButton.Bounds) "Profile actions must share one header position at scale $scale"
                $right=$header.AddShortcutButton.Right
            }
            Assert ($title.Left -eq 0 -and $caption.Left -eq 0 -and $right -eq $page.ClientSize.Width) "Inset header on $($page.Text) at scale $scale"
            $titleBounds=$title.RectangleToScreen($title.ClientRectangle)
            $captionBounds=$caption.RectangleToScreen($caption.ClientRectangle)
            if($i -eq 0) { $firstTitle=$titleBounds; $firstCaption=$captionBounds }
            Assert ($titleBounds -eq $firstTitle -and $captionBounds.Location -eq $firstCaption.Location -and $captionBounds.Height -eq $firstCaption.Height) "Header alignment differs on $($page.Text) at scale $scale"
            $measured=[Windows.Forms.TextRenderer]::MeasureText($caption.Text,$caption.Font)
            Assert ($measured.Width -le $caption.Width -and $measured.Height -le $caption.Height) "Description is clipped on $($page.Text) at scale $scale"
            $hit=$close.Parent.GetChildAtPoint([Drawing.Point]::new($close.Left+1,$close.Top+1))
            Assert ($close.Text -eq 'Close' -and $close.Visible -and $close.Enabled -and $hit -eq $close -and $close.RectangleToScreen($close.ClientRectangle) -eq $closeBounds) "Close moved or is unavailable on $($page.Text)"
        }
        $settings.Sections.SelectedIndex=0
        $editor=$settings.Brightness
        $overlay=$settings.Controls['SaveStatus']
        $editor.Slider.Value=99
        $editor.Slider.Value=100
        $editor.GetType().GetMethod('CommitEdits',[Reflection.BindingFlags]'NonPublic,Instance').Invoke($editor,@())
        $edit=[LocalHdrMenu.MonitorBrightness]::Capture($editor)
        $settings.AppliedBrightness($edit)
        Assert ($overlay.Visible -and $overlay.Text -ceq 'Applied' -and !$overlay.CanSelect) "A temporary change must show a non-focusable Applied overlay at scale $scale"
        Assert ([Math]::Abs($overlay.Width-148*$scale) -le 1 -and [Math]::Abs($overlay.Height-134*$scale) -le 1) "Save overlay did not scale at $scale"
        Assert ([Math]::Abs($overlay.Left*2+$overlay.Width-$settings.ClientSize.Width) -le 1 -and [Math]::Abs($overlay.Top*2+$overlay.Height-$settings.ClientSize.Height) -le 1) "Overlay not centered at scale $scale"
        if ($scale -eq 1) {
            $wait=[Diagnostics.Stopwatch]::StartNew()
            $fadedIn=$solid=$fadedOut=$false
            while ($overlay.Visible -and $wait.ElapsedMilliseconds -lt 3000) {
                $alpha=[OverlayProbe]::Opacity($overlay.Handle)
                if ($alpha -eq 255) { $solid=$true }
                elseif ($alpha -gt 0) {
                    if ($solid) { $fadedOut=$true } else { $fadedIn=$true }
                }
                [Windows.Forms.Application]::DoEvents()
                [Threading.Thread]::Sleep(15)
            }
            Assert (!$overlay.Visible -and $solid) 'Save overlay never reached full opacity or failed to dismiss'
            if ([Windows.Forms.SystemInformation]::IsMenuFadeEnabled -and ![Windows.Forms.SystemInformation]::HighContrast) {
                Assert ($fadedIn -and $fadedOut) 'Save overlay must fade in and out'
            } else {
                Assert (!$fadedIn -and !$fadedOut) 'Disabled animations must skip both fades'
            }
        }
        $settings.Sections.SelectedIndex=1
        $settings.Sections.SelectedIndex=0
        $settings.AppliedBrightness($edit)
        Assert (!$overlay.Visible) 'A late acknowledgement reappeared after switching tabs'
        Assert ($settings.DisplayPicker.Right -eq $settings.DisplayPicker.Parent.ClientSize.Width -and $editor.HdrSettings.Parent.Right -eq $editor.Body.ClientSize.Width) "Brightness controls must reach the right edge at scale $scale"
        $picker=$settings.DisplayPicker
        $label=$picker.Parent.Controls | Where-Object Text -eq 'Display'
        $shortWidth=$picker.Width
        $other=[LocalHdrMenu.MonitorBrightness]@{Name='W'*80; DisplayId='Qg=='}
        $settings.SetDisplays(@($display,$other))
        Assert ($picker.Width -gt $shortWidth -and $picker.Width -le 340*$scale -and $picker.SelectedIndex -eq 0) "Long display name should expand the picker within the header at scale $scale"
        Assert ($label.Right -eq $picker.Left -and $picker.Right -eq $picker.Parent.ClientSize.Width) "Display label or picker misaligned at scale $scale"
        $settings.SetDisplays(@($display))
        Assert ($picker.Width -le $shortWidth -and $label.Right -eq $picker.Left) "Display picker stayed wide after removing a display at scale $scale"
        $switchWidth=$editor.Switching.Width
        foreach ($mode in @('Custom schedule','Follow Windows Night Light','Sunrise & sunset (location)','Follow Windows Night Light','Manual')) {
            $editor.Switching.SelectedItem=$mode
            Check-BrightnessLayout $editor $scale
            Assert ($editor.HdrSettings.Visible -and $editor.HdrSettings.Enabled -and $editor.HdrSettings.Text -eq 'Windows HDR settings') "Windows HDR settings missing in $mode"
            Assert ($editor.HdrSettings.Left -eq $editor.Calibrate.Left -and $editor.HdrSettings.Top -ge $editor.Calibrate.Bottom -and $editor.HdrSettings.Parent.GetRow($editor.HdrSettings) -eq 1+$editor.Calibrate.Parent.GetRow($editor.Calibrate)) 'Windows HDR settings must sit directly below Calibration'
            Assert ($editor.NightLightSettings.Visible -eq ($mode -eq 'Follow Windows Night Light')) "Unexpected Night Light settings visibility in $mode"
            if ($mode -eq 'Sunrise & sunset (location)' -and $scale -eq 1) {
                Assert (-not $editor.Body.VerticalScroll.Visible -and -not $editor.Body.HorizontalScroll.Visible) 'The expanded brightness tab should fit the preferred window size'
            }
        }
        Assert (@($editor.Restore.Parent.Controls | Where-Object { $_ -is [Windows.Forms.CheckBox] }).Count -eq 2) 'Restore brightness should only contain the two restoration options'
        Assert ($editor.Slider.Visible -and -not $editor.DaySlider.Visible) 'Manual mode should show one slider'
        $editor.LoadSettings(4100,2200,'Schedule',480,1080,$false)
        $day=$editor.DaySlider.Parent
        $night=$editor.NightSlider.Parent
        $readout=$editor.Runtime.Parent.Parent
        $value=$readout.Controls | Where-Object Text -eq '100%'
        Assert ($settings.FormBorderStyle -eq 'Sizable') 'Settings must be resizable'
        $width=$settings.Width
        [Windows.Forms.Application]::DoEvents()
        Assert ($value -and $value.Right -le $editor.Runtime.Parent.Left -and $readout.ClientRectangle.Contains($value.Bounds)) "Readout overlaps at width $width and scale $scale"
        Assert ($day.Visible -and $night.Visible -and $day.Top -eq $night.Top -and $day.Right -lt $night.Left) 'Period cards must sit side by side'
        foreach ($card in @($day,$night)) { Check-PanelBounds $card $scale }
        Assert (-not $editor.Slider.Visible -and $day.Controls.Text -contains '62%' -and $night.Controls.Text -contains '24%') 'Scheduled level labels are incorrect'
        $content=$settings.Sections.Parent
        # WinForms can cap MinimumSize just inside the working area on a small desktop.
        $probeForm=[Windows.Forms.Form]::new()
        try {
            $probeForm.Location=$settings.Location
            $probeForm.MinimumSize=[Windows.Forms.Screen]::FromControl($settings).WorkingArea.Size
            $area=$probeForm.MinimumSize
        } finally { $probeForm.Dispose() }
        $settings.Size=[Drawing.Size]::new(100,100)
        [Windows.Forms.Application]::DoEvents()
        $sharedMinimum=$settings.MinimumSize
        $compactBounds=$settings.Bounds
        foreach($tab in @(0,1,2,0)) {
            $settings.Sections.SelectedIndex=$tab
            [Windows.Forms.Application]::DoEvents()
            Assert ($settings.MinimumSize -eq $sharedMinimum -and $settings.Size -eq $sharedMinimum -and $settings.Bounds -eq $compactBounds) "Switching to tab $tab changed the minimum size or window bounds"
            if($content.AutoScrollMinSize.Width -le $content.ClientSize.Width) {
                Assert (-not $content.HorizontalScroll.Visible) "Unexpected horizontal scrollbar on tab $tab"
            } else { Assert ($settings.Width -eq $area.Width) "Width limit allows a horizontal scrollbar on tab $tab" }
            if($content.AutoScrollMinSize.Height -le $content.ClientSize.Height) {
                Assert (-not $content.VerticalScroll.Visible) "Unexpected vertical scrollbar on tab $tab"
            } else { Assert ($settings.Height -eq $area.Height) "Height limit allows a vertical scrollbar on tab $tab" }
            if($tab -eq 0 -and $settings.Height -lt $area.Height) {
                Assert (-not $editor.Body.HorizontalScroll.Visible -and -not $editor.Body.VerticalScroll.Visible) 'The brightness editor should fit at minimum size'
            }
            Assert ($settings.RectangleToScreen($settings.ClientRectangle).Contains($close.RectangleToScreen($close.ClientRectangle))) 'Close must stay within the window'
        }
        $editor.Switching.SelectedItem='Sunrise & sunset (location)'
        $settings.Height=100
        [Windows.Forms.Application]::DoEvents()
        Check-BrightnessLayout $editor $scale
        Assert ($settings.Height -eq $area.Height -or -not $editor.Body.VerticalScroll.Visible) 'The expanded brightness controls should fit at minimum height'
        $settings.Width=$width+80
        [Windows.Forms.Application]::DoEvents()
        Check-BrightnessLayout $editor $scale
        Assert ($settings.Width -gt $width -and $settings.Sections.Width -eq $content.DisplayRectangle.Width) 'Settings pages should expand when widened'
        Assert ($editor.Switching.Width -eq $switchWidth) "Switching dropdown stretched with the window at scale $scale"
        $expandedMinimum=$settings.MinimumSize
        $expandedBounds=$settings.Bounds
        foreach($tab in @(2,1,0)) {
            $settings.Sections.SelectedIndex=$tab
            [Windows.Forms.Application]::DoEvents()
            Assert ($settings.MinimumSize -eq $expandedMinimum -and $settings.Bounds -eq $expandedBounds) "Expanded brightness layout changed window dimensions on tab $tab"
        }
        $unavailable=[LocalHdrMenu.MonitorBrightness]@{Name='HDR off';DisplayId='Qg==';PreferenceKey=('B'*64);HdrOff=$true;Runtime='Manual control'}
        $settings.SetDisplays(@($unavailable)); $settings.DisplayPicker.SelectedIndex=0
        $editor=$settings.Brightness
        Assert ($editor.Slider.Visible -and -not $editor.Slider.Enabled -and -not $editor.DaySlider.Visible) 'HDR off must keep the manual slider visible and disabled'
        $settings.Width=$settings.MinimumSize.Width
        $footer=$close.Parent
        $hdrActions=$footer.Controls | Where-Object { $_.Controls.Text -contains 'Enable HDR' }
        $status=$hdrActions.Controls | Where-Object Text -eq 'HDR is off.'
        $enable=$hdrActions.Controls | Where-Object Text -eq 'Enable HDR'
        $disable=$hdrActions.Controls | Where-Object Text -eq 'Disable HDR'
        $profileCaption=$hdrActions.Controls | Where-Object Text -eq 'HDR profile:'
        $profileLink=$hdrActions.Controls | Where-Object { $_ -is [Windows.Forms.LinkLabel] }
        $profileTip=$settings.GetType().GetField('hdrProfileTip','Instance,NonPublic').GetValue($settings)
        $startup=$footer.Controls['StartWithWindows']
        Assert ($status.Visible -and $enable.Visible -and $enable.Enabled -and -not $disable.Visible -and -not $profileCaption.Visible -and -not $profileLink.Visible) 'Only Enable HDR and the off status should be visible when HDR is off'
        Assert ($enable.Right -le $status.Left -and $status.Right -le $startup.Left) 'The off status should sit between Enable HDR and the checkboxes'
        Assert ($status.Top -eq $close.Top -and $enable.Top -eq $close.Top -and $enable.Bounds -eq $disable.Bounds) 'The HDR controls must align with Close and share one button position'
        $margin=$settings.Padding.Top
        Assert ($settings.ClientSize.Width-$footer.Left-$close.Right -eq $margin -and $footer.Height-$close.Bottom -eq $margin) "Close must match the top tab margin at scale $scale"
        foreach($action in $enable,$settings.Games.UpdateCommunityButton,$settings.Profiles.CopyDiagnosticsButton) {
            Assert ($footer.Left+$action.Parent.Left+$action.Left -eq $margin -and $action.Top -eq $close.Top) "Misaligned footer button '$($action.Text)' at scale $scale"
        }
        foreach($tab in @(1,2)) {
            $settings.Sections.SelectedIndex=$tab
            Assert (-not $status.Visible -and -not $enable.Visible -and -not $disable.Visible) 'The HDR controls must stay on the brightness tab'
        }
        $settings.Sections.SelectedIndex=0
        $unavailable.Busy=$true
        $settings.SetDisplays(@($unavailable))
        Assert (-not $enable.Enabled -and -not $disable.Enabled) 'Both HDR buttons must be disabled during a pending display change'
        $unavailable.Busy=$false
        $value=$editor.Runtime.Parent.Parent.GetControlFromPosition(0,0)
        Assert ($value.Text -eq [string][char]0x2014) 'Missing brightness history should show a dash'
        $editId=[LocalHdrMenu.MonitorBrightness]::Capture($editor).EditId
        $unavailable.LastUsedLevel=3033
        $settings.SetDisplays(@($unavailable))
        Assert ($value.Text -eq '41%' -and $editor.Slider.Value -eq 41 -and -not $editor.LevelEdited -and [LocalHdrMenu.MonitorBrightness]::Capture($editor).EditId -eq $editId) 'Showing the remembered level must align the thumb without generating an edit'
        $unavailable.LastUsedLevel=1000
        $settings.SetDisplays(@($unavailable))
        Assert ($value.AccessibleName -eq 'Last used brightness 0%' -and $editor.Slider.Value -eq 0 -and -not $editor.Slider.Enabled) 'A remembered 0% must be visible and read-only'
        $unavailable.CurrentLevel=4500
        $unavailable.HdrOff=$false
        $unavailable.HdrColorProfile='HDR Calibration'
        $settings.SetDisplays(@($unavailable))
        Assert ($value.AccessibleName -eq 'Manual brightness 70%' -and $editor.Slider.Enabled) 'Re-enabling HDR must restore the live level'
        Assert ($profileCaption.Visible -and $profileLink.Visible -and $profileLink.Text -eq 'HDR Calibration' -and -not $status.Visible -and -not $enable.Visible -and $disable.Visible -and $disable.Enabled) 'HDR on must show its selected profile and only offer Disable HDR'
        Assert ($profileCaption.Bottom -le $profileLink.Top -and $profileCaption.Left -eq $profileLink.Left) 'Even a short profile name must appear below the caption'
        Assert ($profileLink.TabStop -and $profileLink.LinkArea.Start -eq 0 -and $profileLink.LinkArea.Length -eq $profileLink.Text.Length) 'The selected profile name must be clickable'
        Assert ($profileTip.GetToolTip($profileLink) -ceq $unavailable.HdrColorProfile) 'Hovering a short profile name must show its full name'
        $unavailable.HdrColorProfile='HDR Calibration & Reference '+('Wide Gamut '*10)+'2026'
        $settings.SetDisplays(@($unavailable))
        Assert ($profileLink.AutoEllipsis -and $profileLink.Height -eq $profileLink.PreferredHeight -and $profileLink.Right -le $startup.Left) "A long profile must fit one line with an ellipsis at scale $scale"
        Assert ($profileLink.Text -ceq $unavailable.HdrColorProfile -and $profileTip.GetToolTip($profileLink) -ceq $unavailable.HdrColorProfile) 'The link and tooltip must retain the full profile name'
        $unavailable.HdrColorProfile=$null
        $settings.SetDisplays(@($unavailable))
        Assert (-not $profileCaption.Visible -and -not $profileTip.GetToolTip($profileLink)) 'Clearing the profile must hide its caption and remove its tooltip'
        Assert ($profileLink.Visible -and $profileLink.TabStop -and $profileLink.Text -eq 'No HDR profile selected' -and $profileLink.LinkArea.Start -eq 0 -and -not $status.Visible) 'HDR on without a profile must offer a keyboard-accessible link'
        Assert ($disable.Right -le $profileLink.Left -and $profileLink.Right -le $startup.Left -and $profileLink.Top -eq $close.Top) 'The no-profile link should sit beside Disable HDR'
        $linkSize=[Windows.Forms.TextRenderer]::MeasureText($profileLink.Text,$profileLink.Font,$profileLink.Size,[Windows.Forms.TextFormatFlags]::WordBreak)
        Assert ($linkSize.Width -le $profileLink.Width -and $linkSize.Height -le $profileLink.Height) "The no-profile link is clipped at scale $scale"
        if($scale -eq 1) {
            $request=[Collections.Generic.List[string]]::new()
            $handler=[Action[string,object]]{ param($command,$displayId) $request.Add("$command $displayId") }
            $flags=[Reflection.BindingFlags]'Instance,NonPublic'
            $settings.GetType().GetEvent('Command',$flags).GetAddMethod($true).Invoke($settings,@($handler))
            $click=[Windows.Forms.LinkLabel].GetMethod('OnLinkClicked',$flags)
            foreach($profile in @($null,'HDR Calibration')) {
                $unavailable.HdrColorProfile=$profile
                $settings.SetDisplays(@($unavailable))
                $click.Invoke($profileLink,@([Windows.Forms.LinkLabelLinkClickedEventArgs]::new($profileLink.Links[0])))
            }
            Assert (($request -join '|') -ceq 'ColorProfileSettings Qg==|ColorProfileSettings Qg==') 'Both profile links must request settings for the selected display'
            $settings.GetType().GetEvent('Command',$flags).GetRemoveMethod($true).Invoke($settings,@($handler))
        }
        $editor.LoadSettings(4100,2200,'Manual',480,1080,$false)
        $unavailable.LastUsedLevel=3500
        foreach ($off in @($true,$false)) {
            $unavailable.HdrOff=$off
            $unavailable.CurrentLevel=if ($off) { 0 } else { 4500 }
            $settings.SetDisplays(@($unavailable))
            foreach ($mode in $editor.Switching.Items) {
                $editor.Switching.SelectedItem=$mode
                $scheduled=$mode -ne 'Manual'
                if (-not $scheduled) {
                    $statusTop=$editor.Status.Top
                    $restoreTop=$editor.Restore.Parent.Top
                    $manualTrack=$editor.Slider.RectangleToScreen($editor.Slider.ClientRectangle)
                }
                Assert ($editor.Status.Top -eq $statusTop -and $editor.Restore.Parent.Top -eq $restoreTop) "Brightness section height changes in $mode (HDR off=$off, scale=$scale)"
                if ($editor.Slider.Visible) {
                    Assert ($editor.Slider.Parent.ClientRectangle.Contains($editor.Slider.Bounds)) "Main slider clipped in $mode (HDR off=$off, scale=$scale)"
                    $strip=$editor.Slider.Parent
                    $readout=$editor.Runtime.Parent.Parent
                    $steps=@($strip.Controls | Where-Object {$_ -is [LocalHdrMenu.DialogButton]} | Sort-Object Left)
                    Assert ($strip.Height -eq $editor.Slider.Height -and $strip.Width -eq $readout.Width -and $steps.Count -eq 2) "Expected a compact slider with two step buttons in $mode"
                    Assert ($steps[0].Right -le $editor.Slider.Left -and $steps[1].Left -ge $editor.Slider.Right) "Step buttons cover the track in $mode"
                    Assert ($steps[0].Enabled -eq $editor.Slider.Enabled -and $steps[1].Enabled -eq $editor.Slider.Enabled) "Step buttons out of sync in $mode"
                    Assert ($editor.Slider.RectangleToScreen($editor.Slider.ClientRectangle) -eq $manualTrack) "The shared slider moved or resized in $mode (HDR off=$off, scale=$scale)"
                    Check-PanelBounds $editor.Slider.Parent $scale
                }
                Assert $editor.Switching.Enabled "Switching dropdown disabled in $mode (HDR off=$off)"
                Assert ($editor.Slider.Visible -eq ($off -or -not $scheduled) -and $editor.Slider.Enabled -eq (-not $off -and -not $scheduled)) "Wrong main slider state in $mode (HDR off=$off)"
                $percent=if ($off) { 50 } else { 70 }
                Assert ($value.Text -eq "$percent%" -and $editor.Slider.Value -eq $percent) "Readout and slider disagree in $mode (HDR off=$off)"
                Assert ($editor.DaySlider.Visible -eq $scheduled -and $editor.NightSlider.Visible -eq $scheduled -and $editor.DaySlider.Value -eq 62 -and $editor.NightSlider.Value -eq 24) "Day or Night controls changed in $mode (HDR off=$off)"
                Assert ($editor.NightLightSettings.Visible -eq ($mode -eq 'Follow Windows Night Light') -and $editor.LocationSettings.Visible -eq ($mode -eq 'Sunrise & sunset (location)')) "Wrong settings shortcut in $mode (HDR off=$off)"
                Assert ($editor.Status.Text -ne $editor.Runtime.Text) "Duplicate status in $mode (HDR off=$off)"
            }
        }
        if($scale -eq 2) {
            $editor.Dock='None'
            $editor.Width=1024
            $editor.Font=[Drawing.Font]::new('Segoe UI',20)
            [Windows.Forms.Application]::DoEvents()
            foreach($check in $editor.Restore,$editor.Enforce) {
                $label=[Windows.Forms.TextRenderer]::MeasureText($check.Text,$check.Font)
                Assert ($check.Width -ge $label.Width+64) "Clipped restore checkbox at 200%: $($check.Text)"
            }
        }
        $settings.SetDisplays(@())
        Assert (-not $notice.Visible) 'A disconnected display must not offer an HDR action'
        Assert ($null -eq $settings.Brightness -and $close.Visible -and $close.Enabled) 'Close must be available without a display'
    } finally { $settings.Dispose() }
}
Write-Output 'PASS: native structure sizes and brightness panel layout at 100%, 125%, 150%, and 200% scale.'
