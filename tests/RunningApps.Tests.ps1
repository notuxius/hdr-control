# Windows PowerShell 5.1 -STA. Run -LiveInput only in an isolated VM.
param([switch]$LiveInput)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot
Add-Type -AssemblyName System.Windows.Forms,System.Drawing
$probePath=Join-Path $env:TEMP ('hdr-window-picker-'+[Guid]::NewGuid().ToString('N')+'.cs')
@'
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using LocalHdrMenu;

public static class PickerProbe {
    [DllImport("user32.dll")] static extern void mouse_event(uint flags,uint dx,uint dy,uint data,UIntPtr extra);
    [DllImport("user32.dll")] static extern void keybd_event(byte key,byte scan,uint flags,UIntPtr extra);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window,uint flags);
    [StructLayout(LayoutKind.Sequential)] struct CursorInfo { public int Size,Flags; public IntPtr Cursor; public Point Position; }
    [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CursorInfo info);

    public static string Pick(IntPtr target, string action) {
        using(var settings=new Form {StartPosition=FormStartPosition.Manual,Bounds=new Rectangle(140,180,360,220)})
        using(var timer=new Timer {Interval=500}) {
            int tick=0,prompts=0,hovered=0;
            bool completed=false,restored=false,sent=false,clickedDesktop=false;
            string path=null,failure=null;
            var targetPoint=new Point(230,270);
            using(var picker=new RunningGamePicker(settings,retry=>{
                if(retry!=(prompts>0)) failure="The initial and retry instructions arrived out of order.";
                prompts++;
            },result=>{
                completed=true;
                restored=settings.Visible;
                path=result;
            })) {
                timer.Tick+=delegate {
                    if(++tick>=20) { settings.Close(); return; }
                    var cursor=new CursorInfo {Size=Marshal.SizeOf(typeof(CursorInfo))};
                    if(!GetCursorInfo(ref cursor)) { failure="Cannot read the desktop cursor."; settings.Close(); return; }
                    if(completed) {
                        if(cursor.Cursor==Cursors.Hand.Handle) failure="Hand cursor stayed active after "+action+".";
                        settings.Close();
                        return;
                    }
                    if(!sent && prompts>0) {
                        foreach(Form form in Application.OpenForms) {
                            if(form.Visible) failure="A picker window appeared.";
                        }
                        if(failure!=null) { settings.Close(); return; }
                        if(hovered!=prompts) {
                            hovered=prompts;
                            System.Threading.ThreadPool.QueueUserWorkItem(delegate {
                                // Move the mouse first so Windows exits touch cursor suppression.
                                mouse_event(1,1,0,0,UIntPtr.Zero);
                                Cursor.Position=targetPoint;
                            });
                            return;
                        }
                        if(cursor.Position!=targetPoint || (cursor.Flags&1)==0 || cursor.Cursor!=Cursors.Hand.Handle) {
                            failure=String.Format("Expected a visible hand on prompt {0}. Position {1}, flags {2}, cursor {3} (hand {4}), window {5} (picker {6}, game {7}).",
                                prompts,cursor.Position,cursor.Flags,cursor.Cursor,Cursors.Hand.Handle,GetAncestor(WindowFromPoint(targetPoint),2),picker.Handle,target);
                            settings.Close();
                            return;
                        }
                        if(action=="escape") {
                            sent=true;
                            System.Threading.ThreadPool.QueueUserWorkItem(delegate {
                                keybd_event(0x1b,0,0,UIntPtr.Zero);
                                keybd_event(0x1b,0,2,UIntPtr.Zero);
                            });
                        } else if(action=="right") {
                            sent=true;
                            Click(targetPoint,8,16);
                        } else if(!clickedDesktop) {
                            clickedDesktop=true;
                            Click(new Point(40,120),2,4);
                        } else if(prompts==2) {
                            sent=true;
                            Click(targetPoint,2,4);
                        }
                    }
                };
                settings.Shown+=delegate { picker.Start(); timer.Start(); };
                Application.Run(settings);
            }
            if(failure!=null) throw new Exception(failure);
            bool targetOpen=IsWindow(target);
            IntPtr window=GetAncestor(WindowFromPoint(targetPoint),2);
            if(!completed || !restored || !targetOpen || window!=target) {
                throw new Exception(String.Format("Picker {0} did not finish as expected. Completed: {1}. Settings restored: {2}. Target open: {3}. Prompts: {4}. Sent final input: {5}. Window at target point: {6} (expected {7}).",
                    action,completed,restored,targetOpen,prompts,sent,window,target));
            }
            return path;
        }
    }
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr window);
    static void Click(Point point,uint down,uint up) {
        // Windows calls the hooks on the picker thread, which needs to keep pumping messages.
        System.Threading.ThreadPool.QueueUserWorkItem(delegate {
            Cursor.Position=point;
            mouse_event(down,0,0,0,UIntPtr.Zero);
            mouse_event(up,0,0,0,UIntPtr.Zero);
        });
    }

    [StructLayout(LayoutKind.Sequential)] struct RawDevice {public ushort Page,Usage;public uint Flags;public IntPtr Target;}
    [DllImport("user32.dll")] static extern uint GetRegisteredRawInputDevices([Out] RawDevice[] devices,ref uint count,uint size);
    public static bool HasMouseRegistration() {
        uint count=0,size=(uint)Marshal.SizeOf(typeof(RawDevice));
        GetRegisteredRawInputDevices(null,ref count,size); if(count==0) return false;
        var devices=new RawDevice[count];
        if(GetRegisteredRawInputDevices(devices,ref count,size)==UInt32.MaxValue) throw new Exception("Cannot inspect raw input registration");
        foreach(var device in devices) if(device.Page==1 && device.Usage==2 && device.Target!=IntPtr.Zero && device.Flags==0x100) return true;
        return false;
    }
}
'@ | Set-Content -LiteralPath $probePath -Encoding UTF8
try {
    Add-Type -Path @((Join-Path $repo 'TrayTheme.cs'),(Join-Path $repo 'ProfilesUi.cs'),$probePath) -ReferencedAssemblies System.Windows.Forms,System.Drawing,UIAutomationProvider,UIAutomationTypes,WindowsBase
} finally {Remove-Item -LiteralPath $probePath}
function Assert($condition,$message) {if(-not $condition){throw $message}}

$icon=[Windows.Forms.NotifyIcon]::new();$left=[Windows.Forms.ContextMenuStrip]::new();$right=[Windows.Forms.ContextMenuStrip]::new()
try {
    $tracker=[LocalHdrMenu.TrayPressTracker]::new($icon,$left,$right)
    $thread=$tracker.GetType().GetField('inputThread',[Reflection.BindingFlags]'Instance,NonPublic').GetValue($tracker)
    Assert ($tracker.IsListening -and [PickerProbe]::HasMouseRegistration()) 'Asynchronous mouse registration missing'
    $tracker.Dispose();$tracker.Dispose()
    Assert (-not $thread.IsAlive -and -not [PickerProbe]::HasMouseRegistration()) 'Mouse observer shutdown failed'
} finally {if($tracker){$tracker.Dispose()};$icon.Dispose();$left.Dispose();$right.Dispose()}
'PASS: running game picker compiled and asynchronous tray mouse observer started and stopped.'

if (!$LiveInput) { return }
$targetPath=Join-Path $env:TEMP ('Click Target '+[Guid]::NewGuid().ToString('N')+'.exe')
$clickLog=$targetPath+'.click'
$target=$null
try {
    Add-Type -TypeDefinition @'
using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
public static class ClickTarget {
    [STAThread] public static void Main() {
        using(var form=new Form {Text="Game window fixture",StartPosition=FormStartPosition.Manual,Bounds=new Rectangle(160,200,320,180)}) {
            var child=new Panel {Dock=DockStyle.Fill,Cursor=Cursors.IBeam};
            child.MouseDown+=delegate { File.WriteAllText(Application.ExecutablePath+".click","clicked"); };
            form.Controls.Add(child);
            Application.Run(form);
        }
    }
}
'@ -ReferencedAssemblies System.Windows.Forms,System.Drawing -OutputAssembly $targetPath -OutputType WindowsApplication
    $target=Start-Process -FilePath $targetPath -PassThru
    $watch=[Diagnostics.Stopwatch]::StartNew()
    do {
        $target.Refresh()
        if($target.MainWindowHandle -ne [IntPtr]::Zero) {break}
        Start-Sleep -Milliseconds 25
    } while (!$target.HasExited -and $watch.ElapsedMilliseconds -lt 8000)
    Assert ($target.MainWindowHandle -ne [IntPtr]::Zero) 'Target window did not open'
    $path=[PickerProbe]::Pick($target.MainWindowHandle,'left')
    Assert ($path -eq $targetPath) "Click should return the executable under the child window after retry ($path)"
    foreach($action in 'right','escape') {
        $cancelledPath=[PickerProbe]::Pick($target.MainWindowHandle,$action)
        Assert (!$cancelledPath) "$action should cancel without selecting an executable"
    }
    Assert (!(Test-Path -LiteralPath $clickLog)) 'A selection or cancellation click went through to the target'
    'PASS: hand cursor while picking and retrying, normal cursor on exit, no picker window, left-click selects, right-click and Escape cancel, and clicks do not reach the target.'
} finally {
    if($target) {
        if(!$target.HasExited) {$target.Kill();$target.WaitForExit()}
        $target.Dispose()
    }
    [IO.File]::Delete($targetPath)
    [IO.File]::Delete($clickLog)
}
