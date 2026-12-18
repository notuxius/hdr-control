using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace LocalHdrMenu {
    public sealed class DisplayChoice {
        public string Key, Label;
        public DisplayChoice(string key,string label) { Key=key; Label=label; }
        public override string ToString() { return Label; }
    }
    public sealed class HdrEventWindow : Form {
        [DllImport("user32.dll",SetLastError=true)] static extern bool RegisterHotKey(IntPtr window,int id,uint modifiers,uint key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window,int id);
        readonly List<int> ids=new List<int>();
        readonly Dictionary<int,Process> watchedGames=new Dictionary<int,Process>();
        readonly System.Windows.Forms.Timer exitTimer=new System.Windows.Forms.Timer();
        public event EventHandler GameExitCheck;
        public event EventHandler DisplayChanged;
        public event EventHandler DisplayCommandCompleted;
        public event EventHandler HotkeyPressed;
        public int LastHotkey;
        public HdrEventWindow() {
            ShowInTaskbar=false; var handle=Handle;
            exitTimer.Tick+=delegate {
                exitTimer.Stop();
                if (GameExitCheck!=null) GameExitCheck(this,EventArgs.Empty);
            };
        }
        public void ScheduleExitCheck(int milliseconds) {
            exitTimer.Stop();
            if (milliseconds>0) { exitTimer.Interval=milliseconds; exitTimer.Start(); }
        }
        public void WatchGames(int[] processIds) {
            var current=new HashSet<int>(processIds);
            foreach (int id in new List<int>(watchedGames.Keys)) {
                if (!current.Contains(id)) { watchedGames[id].Dispose(); watchedGames.Remove(id); }
            }
            foreach (int id in current) {
                if (watchedGames.ContainsKey(id)) continue;
                Process game=null;
                try {
                    game=Process.GetProcessById(id);
                    game.SynchronizingObject=this;
                    game.Exited+=OnGameExited;
                    game.EnableRaisingEvents=true;
                    watchedGames.Add(id,game);
                    game=null; // The window now owns this handle.
                } catch (ArgumentException) { ScheduleExitCheck(1); } // Already exited.
                catch (InvalidOperationException) { ScheduleExitCheck(1); }
                catch (System.ComponentModel.Win32Exception) { } // Protected game: rely on regular scans.
                finally { if (game!=null) game.Dispose(); }
            }
        }
        void OnGameExited(object sender,EventArgs args) {
            if (!IsDisposed && !Disposing) ScheduleExitCheck(1);
        }
        public void WatchDisplayCommand(Process command) {
            int queued = 0;
            EventHandler completed = delegate(object sender,EventArgs args) {
                if (Interlocked.Exchange(ref queued,1) == 0) OnDisplayCommandExited(sender,args);
            };
            command.Exited += completed;
            try {
                if (command.HasExited) completed(command,EventArgs.Empty);
                else command.EnableRaisingEvents = true;
            } catch (InvalidOperationException) { } // The periodic refresh can still check completion.
            catch (System.ComponentModel.Win32Exception) { }
        }
        void OnDisplayCommandExited(object sender,EventArgs args) {
            try {
                BeginInvoke((MethodInvoker)delegate {
                    if (DisplayCommandCompleted != null) DisplayCommandCompleted(sender,args);
                });
            } catch (InvalidOperationException) { } // The tray window is closing.
        }
        public bool Bind(int id,uint modifiers,uint key) {
            if (!RegisterHotKey(Handle,id,modifiers|0x4000,key)) return false;
            ids.Add(id); return true;
        }
        public void ClearHotkeys() { foreach(int id in ids) UnregisterHotKey(Handle,id); ids.Clear(); }
        protected override void WndProc(ref Message m) {
            if (m.Msg==0x007e || (m.Msg==0x0218 && (m.WParam.ToInt32()==7 || m.WParam.ToInt32()==18))) {
                if (DisplayChanged!=null) DisplayChanged(this,EventArgs.Empty);
            }
            if (m.Msg==0x0312) { LastHotkey=m.WParam.ToInt32(); if (HotkeyPressed!=null) HotkeyPressed(this,EventArgs.Empty); }
            base.WndProc(ref m);
        }
        protected override void Dispose(bool disposing) {
            if (disposing) {
                ClearHotkeys();
                exitTimer.Dispose();
                foreach (Process game in watchedGames.Values) game.Dispose();
                watchedGames.Clear();
            }
            base.Dispose(disposing);
        }
    }
    public static class ProfileUi {
        public static void Initialize(Form form,string title,int width,int height,bool fixedSize=false) {
            form.Text=title; form.Font=new Font("Segoe UI",10);
            form.AutoScaleDimensions=new SizeF(96,96); form.AutoScaleMode=AutoScaleMode.Dpi;
            if(fixedSize) { form.FormBorderStyle=FormBorderStyle.FixedDialog; form.MaximizeBox=false; }
            form.ClientSize=new Size(width,height);
            if(!fixedSize) form.MinimumSize=new Size(width+16,height+39);
            form.StartPosition=FormStartPosition.CenterScreen;
        }
        public static void AddHeader(Form form,string title,string caption) {
            form.SuspendLayout();
            var anchors=new Dictionary<Control,AnchorStyles>();
            foreach(Control child in form.Controls) { anchors[child]=child.Anchor; child.Anchor=AnchorStyles.Top|AnchorStyles.Left; child.Top+=96; }
            form.ClientSize=new Size(form.ClientSize.Width,form.ClientSize.Height+96);
            form.MinimumSize=new Size(form.MinimumSize.Width,form.MinimumSize.Height+96);
            foreach(var pair in anchors) pair.Key.Anchor=pair.Value;
            form.Controls.Add(DialogTheme.Heading(title,16,16,form.ClientSize.Width-32));
            form.Controls.Add(DialogTheme.Caption(caption,16,59,form.ClientSize.Width-32,28));
            form.ResumeLayout(false);
        }
        public static void Theme(Control control) { DialogTheme.Apply(control); }
        internal static bool ScrollOversizedEditor(Form form) {
            if(form.AutoScroll) return true;
            var area=Screen.FromControl(form).WorkingArea;
            if(form.Width<=area.Width && form.Height<=area.Height) return false;
            form.AutoScroll=true;
            form.AutoScrollMargin=new Size(form.Font.Height,form.Font.Height);
            form.MinimumSize=new Size(Math.Min(form.MinimumSize.Width,area.Width),Math.Min(form.MinimumSize.Height,area.Height));
            form.Size=new Size(Math.Min(form.Width,area.Width),Math.Min(form.Height,area.Height));
            return true;
        }
        public static Label Label(string text,int x,int y,int width=190) { return new Label {Text=text,Bounds=new Rectangle(x,y,width,26)}; }
        internal static Button Button(string text,ButtonIcon icon,int x,int y,int width=105) {
            return new DialogButton(icon) {Text=text,Bounds=new Rectangle(x,y,width,36)};
        }
        sealed class MonitorGrid : DataGridView {
            internal MonitorGrid() { DoubleBuffered=true; }
        }
        public static DataGridView Grid(int x,int y,int width,int height) {
            return new MonitorGrid {Bounds=new Rectangle(x,y,width,height),Anchor=AnchorStyles.Top|AnchorStyles.Bottom|AnchorStyles.Left|AnchorStyles.Right,
                AllowUserToAddRows=false,AllowUserToDeleteRows=false,RowHeadersVisible=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,
                SelectionMode=DataGridViewSelectionMode.FullRowSelect,MultiSelect=false};
        }
    }
    public sealed class GameRuleForm : DialogForm {
        public readonly DialogTextInput Executable=new DialogTextInput(), ExactPath=new DialogTextInput(), LaunchPath=new DialogTextInput(), Arguments=new DialogTextInput(), WorkingDirectory=new DialogTextInput();
        public readonly CheckBox RuleEnabled=new DialogCheckBox();
        public readonly DialogNumberInput StartDelay=new DialogNumberInput(), ExitDelay=new DialogNumberInput();
        public readonly DialogComboBox ExitPolicy=new DialogComboBox();
        public readonly CheckedListBox Targets=new DialogCheckedListBox();
        public readonly Button SaveButton;
        public GameRuleForm() {
            ProfileUi.Initialize(this,"Game HDR settings",680,650);
            Controls.Add(ProfileUi.Label("Executable to watch",16,18)); Executable.SetBounds(220,16,340,28);
            var browseWatch=BrowseButton("Browse for executable to watch",Executable.Top,delegate(string path) {
                Executable.Text=Path.GetFileName(path);
                if(!String.IsNullOrWhiteSpace(ExactPath.Text)) ExactPath.Text=path;
            });
            RuleEnabled.Text="Enable this game (unchecked excludes it)"; RuleEnabled.SetBounds(220,51,440,28);
            Controls.Add(ProfileUi.Label("Exact path (optional)",16,91)); ExactPath.SetBounds(220,89,440,28);
            Controls.Add(ProfileUi.Label("Monitors",16,130)); Targets.SetBounds(220,128,440,112); Targets.CheckOnClick=true;
            Controls.Add(ProfileUi.Label("No selection means all active HDR monitors.",220,244,440));
            Controls.Add(ProfileUi.Label("Delay before HDR (s)",16,281)); StartDelay.SetBounds(220,275,140,36); StartDelay.Maximum=300;
            Controls.Add(ProfileUi.Label("After exit (s)",380,281,130)); ExitDelay.SetBounds(520,275,140,36); ExitDelay.Minimum=0; ExitDelay.Maximum=300;
            Controls.Add(ProfileUi.Label("When the game exits",16,320)); ExitPolicy.Location=new Point(220,318);
            ExitPolicy.Items.AddRange(new object[]{"Use default","Return to SDR","Restore previous state"}); ExitPolicy.SelectedIndex=0;
            Controls.Add(ProfileUi.Label("Launch with HDR",16,366)); LaunchPath.SetBounds(220,364,340,28);
            var browseLaunch=BrowseButton("Browse for program to launch with HDR",LaunchPath.Top,delegate(string path) {
                LaunchPath.Text=path;
                if(String.IsNullOrWhiteSpace(Executable.Text)) Executable.Text=Path.GetFileName(path);
            });
            Controls.Add(ProfileUi.Label("Arguments",16,407)); Arguments.SetBounds(220,405,440,28);
            Controls.Add(ProfileUi.Label("Working directory",16,448)); WorkingDirectory.SetBounds(220,446,440,28);
            var note=ProfileUi.Label("Launch with HDR enables and verifies the selected displays before starting this program.\r\nFor launchers, set Executable to watch to the actual game. The handoff timeout is 45 seconds.\r\nExact path is optional; leave it blank for store-independent executable matching.",16,495,644); note.Height=82;
            SaveButton=ProfileUi.Button("Save",ButtonIcon.Save,440,600,105); SaveButton.DialogResult=DialogResult.OK;
            var cancel=ProfileUi.Button("Cancel",ButtonIcon.Close,555,600,105); cancel.DialogResult=DialogResult.Cancel;
            AcceptButton=SaveButton; CancelButton=cancel;
            var controls=new Control[]{Executable,browseWatch,RuleEnabled,ExactPath,Targets,StartDelay,ExitDelay,ExitPolicy,LaunchPath,browseLaunch,Arguments,WorkingDirectory,note,SaveButton,cancel};
            Controls.AddRange(controls);
            for(int i=0;i<controls.Length;i++) controls[i].TabIndex=i;
            var inputs=new DialogTextInput[]{Executable,ExactPath,StartDelay,ExitDelay,LaunchPath,Arguments,WorkingDirectory};
            string[] names={"Executable to watch","Exact path (optional)","Delay before HDR in seconds","Delay after exit in seconds","Launch executable","Launch arguments","Working directory"};
            for(int i=0;i<inputs.Length;i++) { inputs[i].Height=36; inputs[i].AccessibleName=names[i]; }
            ProfileUi.AddHeader(this,"Game HDR settings","Choose a game, its displays, and how HDR behaves when it starts and exits.");
            Load+=delegate {
                if(ProfileUi.ScrollOversizedEditor(this)) return;
                SaveButton.Anchor=cancel.Anchor=AnchorStyles.Bottom|AnchorStyles.Right;
                SaveButton.Top=cancel.Top=ClientSize.Height-SaveButton.Height-Font.Height;
            };
            ProfileUi.Theme(this);
            foreach(var input in inputs) input.ApplyTheme();
        }
        Button BrowseButton(string title,int top,Action<string> selected) {
            var button=ProfileUi.Button("Browse...",ButtonIcon.Browse,568,top,92);
            button.AccessibleName=title;
            button.Click+=delegate {
                using(var dialog=new OpenFileDialog {Title=title,Filter="Programs (*.exe)|*.exe",CheckFileExists=true,RestoreDirectory=true}) {
                    if(dialog.ShowDialog(this)==DialogResult.OK) selected(dialog.FileName);
                }
            };
            return button;
        }
        public void AddTarget(string key,string label,bool selected) { Targets.Items.Add(new DisplayChoice(key,label),selected); }
        public string[] SelectedTargets() { var keys=new List<string>(); foreach(DisplayChoice item in Targets.CheckedItems) keys.Add(item.Key); return keys.ToArray(); }
    }
    sealed class RunningGamePicker : NativeWindow, IDisposable {
        delegate IntPtr InputHook(int code,IntPtr message,IntPtr data);
        [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern IntPtr SetWindowsHookEx(int type,InputHook callback,IntPtr module,uint threadId);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook,int code,IntPtr message,IntPtr data);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window,uint flags);
        [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint processId);
        [DllImport("kernel32.dll")] static extern uint GetCurrentProcessId();
        [DllImport("kernel32.dll")] static extern SafeProcessHandle OpenProcess(uint access,bool inherit,uint processId);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern bool QueryFullProcessImageNameW(SafeProcessHandle process,uint flags,StringBuilder path,ref int length);
        const int Left=1, Right=2, Escape=4;
        static readonly string systemApps=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"SystemApps")+Path.DirectorySeparatorChar;
        static readonly string shellHost=Path.Combine(Environment.SystemDirectory,"ShellHost.exe");
        readonly Form settings;
        readonly Action<bool> showPrompt;
        readonly Action<string> completed;
        readonly InputHook mouseCallback,keyboardCallback;
        IntPtr mouseHook,keyboardHook;
        int pressed;
        bool completing;
        Point? selectedPoint;

        internal RunningGamePicker(Form settings,Action<bool> showPrompt,Action<string> completed) {
            this.settings=settings;
            this.showPrompt=showPrompt;
            this.completed=completed;
            mouseCallback=OnMouse;
            keyboardCallback=OnKeyboard;
        }
        internal void Start() {
            IntPtr module=GetModuleHandle(null);
            mouseHook=SetWindowsHookEx(14 /* WH_MOUSE_LL */,mouseCallback,module,0);
            if(mouseHook==IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
            keyboardHook=SetWindowsHookEx(13 /* WH_KEYBOARD_LL */,keyboardCallback,module,0);
            if(keyboardHook==IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
            // Own the cursor over other apps without drawing over them or taking focus.
            var screen=SystemInformation.VirtualScreen;
            CreateHandle(new CreateParams {
                Style=unchecked((int)0x90000000), // WS_POPUP | WS_VISIBLE
                ExStyle=0x08200088, // NOACTIVATE | NOREDIRECTIONBITMAP | TOOLWINDOW | TOPMOST
                X=screen.Left,Y=screen.Top,Width=screen.Width,Height=screen.Height
            });
            settings.Hide();
            showPrompt(false);
        }
        protected override void WndProc(ref Message m) {
            if(m.Msg==0x0020 /* WM_SETCURSOR */) {
                Cursor.Current=Cursors.Hand;
                m.Result=(IntPtr)1;
                return;
            }
            if(m.Msg==0x0084 /* WM_NCHITTEST */ && completing) {
                m.Result=(IntPtr)(-1); // HTTRANSPARENT lets WindowFromPoint find the game.
                return;
            }
            base.WndProc(ref m);
        }
        IntPtr OnMouse(int code,IntPtr message,IntPtr data) {
            if(code==0) {
                switch(message.ToInt32()) {
                    case 0x0201: if(Capture(Left,true,data)) return (IntPtr)1; break;  // WM_LBUTTONDOWN
                    case 0x0202: if(Capture(Left,false,data)) return (IntPtr)1; break;
                    case 0x0204: if(Capture(Right,true,data)) return (IntPtr)1; break; // WM_RBUTTONDOWN
                    case 0x0205: if(Capture(Right,false,data)) return (IntPtr)1; break;
                }
            }
            return CallNextHookEx(IntPtr.Zero,code,message,data);
        }
        IntPtr OnKeyboard(int code,IntPtr message,IntPtr data) {
            if(code==0 && Marshal.ReadInt32(data)==(int)Keys.Escape) {
                int keyMessage=message.ToInt32();
                bool down=keyMessage==0x0100 || keyMessage==0x0104; // WM_KEYDOWN, WM_SYSKEYDOWN
                if(Capture(Escape,down,data)) return (IntPtr)1;
            }
            return CallNextHookEx(IntPtr.Zero,code,message,data);
        }
        bool Capture(int button,bool down,IntPtr data) {
            if(down) {
                if(!completing) pressed|=button;
                return (pressed&button)!=0;
            }
            if((pressed&button)==0) return false;
            pressed&=~button;
            if(!completing || button!=Left) {
                selectedPoint=button==Left ? new Point(Marshal.ReadInt32(data),Marshal.ReadInt32(data,4)) : (Point?)null;
            }
            completing=true;
            // Keep both halves of the click out of the game and resolve the window outside the hook.
            if(pressed==0) settings.BeginInvoke(new MethodInvoker(ResolveSelection));
            return true;
        }
        void ResolveSelection() {
            if(mouseHook==IntPtr.Zero) return;
            string path=selectedPoint.HasValue ? ExecutableAt(selectedPoint.Value) : null;
            if(selectedPoint.HasValue && path==null) {
                completing=false;
                showPrompt(true);
                return;
            }
            Dispose();
            settings.Show();
            settings.Activate();
            completed(path);
        }
        public void Dispose() {
            if(Handle!=IntPtr.Zero) DestroyHandle();
            if(mouseHook!=IntPtr.Zero) {
                UnhookWindowsHookEx(mouseHook);
                mouseHook=IntPtr.Zero;
            }
            if(keyboardHook!=IntPtr.Zero) {
                UnhookWindowsHookEx(keyboardHook);
                keyboardHook=IntPtr.Zero;
            }
        }
        static string ExecutableAt(Point point) {
            IntPtr window=GetAncestor(WindowFromPoint(point),2 /* GA_ROOT */);
            if(window==IntPtr.Zero) return null;
            uint pid,shellPid=0;
            GetWindowThreadProcessId(window,out pid);
            IntPtr shell=GetShellWindow();
            if(shell!=IntPtr.Zero) GetWindowThreadProcessId(shell,out shellPid);
            if(pid==0 || pid==shellPid || pid==GetCurrentProcessId()) return null;
            using(var process=OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */,false,pid)) {
                if(process.IsInvalid) return null;
                int length=32768;
                var path=new StringBuilder(length);
                if(!QueryFullProcessImageNameW(process,0,path,ref length)) return null;
                string executablePath=path.ToString();
                // The notification banner can cover part of the game.
                if(executablePath.StartsWith(systemApps,StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(executablePath,shellHost,StringComparison.OrdinalIgnoreCase)) return null;
                return String.Equals(Path.GetExtension(executablePath),".exe",StringComparison.OrdinalIgnoreCase) ? executablePath : null;
            }
        }
    }
    public sealed class PresetForm : DialogForm {
        public sealed class PresetDisplay {
            public string Key,Label;
            public bool Included,Enabled;
            internal bool BuiltIn;
            internal string Percent;
            internal decimal Current;
            internal string Status { get { return !Included?"Skipped":Enabled?"HDR on":"HDR off"; } }
            public override string ToString() { return Label+", "+Status; }
            internal bool ReadPercent(out decimal value) {
                value=Current;
                if(String.IsNullOrWhiteSpace(Percent)) return true;
                const System.Globalization.NumberStyles style=System.Globalization.NumberStyles.AllowDecimalPoint;
                return (decimal.TryParse(Percent,style,null,out value) ||
                    decimal.TryParse(Percent,style,System.Globalization.CultureInfo.InvariantCulture,out value)) && value>=0 && value<=100;
            }
            public int? Level {
                get {
                    if(!Included || !Enabled || String.IsNullOrWhiteSpace(Percent)) return null;
                    decimal value;
                    if(!ReadPercent(out value)) throw new FormatException("SDR brightness must be between 0 and 100%.");
                    return (int)Math.Round(1000+50*value);
                }
            }
        }
        sealed class Option : RadioButton {
            internal Option(string text,int top) {
                Text=text; Cursor=Cursors.Hand; SetBounds(0,top,300,34);
                DoubleBuffered=true;
            }
            protected override void OnPaint(PaintEventArgs e) {
                if(SystemInformation.HighContrast) { base.OnPaint(e); return; }
                var g=e.Graphics;
                g.Clear(BackColor);
                g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                float size=Font.Height*.86f;
                var circle=new RectangleF(2,(Height-size)/2,size,size);
                using(var pen=new Pen(Checked?DialogTheme.Accent:DialogTheme.Muted,Math.Max(1,size/12)))
                    g.DrawEllipse(pen,circle);
                if(Checked) using(var brush=new SolidBrush(DialogTheme.Accent)) {
                    circle.Inflate(-size/5,-size/5);
                    g.FillEllipse(brush,circle);
                }
                var text=ClientRectangle;
                text.X=(int)(size*1.7f); text.Width-=text.X;
                TextRenderer.DrawText(g,Text,Font,text,ForeColor,TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
                if(Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,ClientRectangle,ForeColor,BackColor);
            }
        }
        sealed class PercentInput : DialogTextInput {
            protected override int ReservedWidth { get { return Font.Height; } }
            protected override void OnPaint(PaintEventArgs e) {
                base.OnPaint(e);
                var unit=new Rectangle(Editor.Right,0,ReservedWidth,Height);
                TextRenderer.DrawText(e.Graphics,"%",Font,unit,ForeColor,TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter);
            }
        }
        sealed class MonitorList : ListBox {
            protected override void WndProc(ref Message m) {
                if(!DialogTheme.EraseListBackground(this,ref m)) base.WndProc(ref m);
            }
            protected override void OnDrawItem(DrawItemEventArgs e) {
                if(e.Index>=0) DialogTheme.DrawBufferedRow(e,base.OnDrawItem);
            }
        }
        public readonly DialogTextInput PresetName=new DialogTextInput(), Percent=new PercentInput();
        public readonly ListBox Displays=new MonitorList {DrawMode=DrawMode.OwnerDrawFixed,BorderStyle=BorderStyle.None,IntegralHeight=false,AccessibleName="Monitors"};
        public readonly RadioButton LeaveUnchanged=new Option("Leave unchanged",0), HdrOff=new Option("Turn HDR off",35), HdrOn=new Option("Turn HDR on",70);
        public readonly DialogSlider Slider=new DialogSlider();
        public readonly Button KeepCurrent=new Button {Text="Keep current",AccessibleName="Keep current SDR brightness"};
        public readonly Button SetAll=new Button {Text="Set all",Visible=false};
        readonly Button save=ProfileUi.Button("Save",ButtonIcon.Save,504,366);
        readonly Panel details=new Panel {Visible=false}, brightness=new Panel();
        readonly Label unchanged=new Label {Text="Unchanged",Tag="muted",TextAlign=ContentAlignment.MiddleCenter};
        readonly Label status=DialogTheme.Caption("",16,371,470,28);
        readonly ContextMenuStrip menu=new ContextMenuStrip();
        readonly ToolTip tip=new ToolTip();
        PresetDisplay Selected { get { return (PresetDisplay)Displays.SelectedItem; } }
        bool updating;

        public PresetForm() {
            ProfileUi.Initialize(this,"Display preset",740,418);
            Controls.Add(ProfileUi.Label("Preset name",16,24,128));
            PresetName.SetBounds(160,16,564,36); PresetName.AccessibleName="Preset name";
            PresetName.Editor.MaxLength=80;
            PresetName.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
            var title=ProfileUi.Label("Monitors",16,74);
            title.Font=new Font("Segoe UI Semibold",14); title.Height=32;
            SetAll.SetBounds(626,70,98,34);
            SetAll.Anchor=AnchorStyles.Top|AnchorStyles.Right;
            SetAll.Padding=new Padding(0,0,18,0);
            SetAll.Paint+=delegate(object sender,PaintEventArgs e) {
                int x=SetAll.Width-SetAll.Height/2,y=SetAll.Height/2,d=SetAll.Height/8;
                e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using(var pen=new Pen(SetAll.ForeColor,Math.Max(1,d*.35f)))
                    e.Graphics.DrawLines(pen,new[]{new Point(x-d,y-d/2),new Point(x,y+d/2),new Point(x+d,y-d/2)});
            };
            menu.Items.Add("Skip all",null,delegate { SetAllDisplays(false,null); });
            menu.Items.Add("Turn HDR off for all",null,delegate { SetAllDisplays(true,false); });
            menu.Items.Add("Turn HDR on for all",null,delegate { SetAllDisplays(true,true); });
            menu.Items.Add("Include all",null,delegate { SetAllDisplays(true,null); });
            TrayMenuTheme.Apply(menu,Font);
            SetAll.Click+=delegate { menu.Show(SetAll,new Point(SetAll.Width,SetAll.Height),ToolStripDropDownDirection.BelowLeft); };

            var body=new BrightnessCard {Bounds=new Rectangle(16,114,708,232),Anchor=AnchorStyles.Top|AnchorStyles.Bottom|AnchorStyles.Left|AnchorStyles.Right};
            var divider=new Panel {Bounds=new Rectangle(283,0,1,232),Anchor=AnchorStyles.Top|AnchorStyles.Bottom|AnchorStyles.Left};
            Displays.SetBounds(8,8,267,216);
            Displays.Anchor=AnchorStyles.Top|AnchorStyles.Bottom|AnchorStyles.Left;
            Displays.ItemHeight=64;
            Displays.FontChanged+=delegate { Displays.ItemHeight=Displays.Font.Height*3+Displays.Font.Height/3; };
            Displays.DrawItem+=DrawMonitor;
            Displays.SelectedIndexChanged+=delegate { ShowDisplay(); };
            Displays.MouseMove+=delegate(object sender,MouseEventArgs e) {
                int i=Displays.IndexFromPoint(e.Location);
                string text=i<0?"":Displays.Items[i].ToString();
                if(tip.GetToolTip(Displays)!=text) tip.SetToolTip(Displays,text);
            };
            details.SetBounds(303,16,385,200);
            body.Controls.AddRange(new Control[]{Displays,divider,details});
            body.Layout+=delegate {
                int split=body.ClientSize.Width*2/5;
                Displays.Width=split-2*Displays.Left;
                divider.Left=split;
                details.SetBounds(split+details.Top,details.Top,body.ClientSize.Width-split-2*details.Top,details.Height);
            };
            details.Controls.AddRange(new Control[]{LeaveUnchanged,HdrOff,HdrOn,brightness});
            foreach(var option in new[]{LeaveUnchanged,HdrOff,HdrOn}) option.CheckedChanged+=ChangeAction;
            brightness.SetBounds(0,115,details.Width,85);
            brightness.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
            var caption=DialogTheme.Caption("SDR brightness",26,6,170,26);
            var sun=new Label {Bounds=new Rectangle(0,6,20,20)};
            sun.Paint+=delegate(object sender,PaintEventArgs e) {
                UiIcons.Draw(e.Graphics,ButtonIcon.Brightness,0,0,sun.Width,caption.ForeColor,sun.BackColor);
            };
            unchanged.Bounds=KeepCurrent.Bounds=new Rectangle(brightness.Width-122,0,122,32);
            unchanged.Anchor=KeepCurrent.Anchor=AnchorStyles.Top|AnchorStyles.Right;
            KeepCurrent.Click+=delegate { Percent.Text=""; };
            brightness.Controls.AddRange(new Control[]{sun,caption,KeepCurrent,unchanged});
            DialogSlider.AddBrightnessRow(brightness,Slider,new Rectangle(0,40,brightness.Width-106,36),"SDR brightness",Step);
            Percent.SetBounds(brightness.Width-94,40,90,36); Percent.AccessibleName="SDR brightness percent";
            Percent.Editor.TextAlign=HorizontalAlignment.Right;
            Percent.Anchor=AnchorStyles.Top|AnchorStyles.Right;
            brightness.Controls.Add(Percent);
            Percent.Editor.TextChanged+=delegate {
                if(updating || Selected==null) return;
                Selected.Percent=Percent.Text;
                UpdateSlider();
                ValidatePreset();
            };
            Percent.Editor.KeyDown+=delegate(object sender,KeyEventArgs e) {
                if(e.KeyCode==Keys.Up || e.KeyCode==Keys.Down) { Step(e.KeyCode==Keys.Up?1:-1); e.SuppressKeyPress=true; }
            };
            Slider.ValueChanged+=delegate { if(!updating) Percent.Text=Slider.Value.ToString(); };
            save.DialogResult=DialogResult.OK;
            var cancel=ProfileUi.Button("Cancel",ButtonIcon.Close,619,366); cancel.DialogResult=DialogResult.Cancel;
            save.Anchor=cancel.Anchor=AnchorStyles.Bottom|AnchorStyles.Right;
            status.Anchor=AnchorStyles.Bottom|AnchorStyles.Left|AnchorStyles.Right;
            status.AutoEllipsis=true; status.UseMnemonic=false;
            Controls.AddRange(new Control[]{PresetName,title,SetAll,body,status,save,cancel});
            AcceptButton=save; CancelButton=cancel;
            ProfileUi.AddHeader(this,"Display preset","Save a display setup you can apply in one step.");
            ProfileUi.Theme(this);
            if(!SystemInformation.HighContrast) {
                body.BackColor=Displays.BackColor=details.BackColor=brightness.BackColor=DialogTheme.Surface;
                divider.BackColor=DialogTheme.Border;
                foreach(Control c in details.Controls) c.BackColor=DialogTheme.Surface;
                foreach(Control c in brightness.Controls) c.BackColor=DialogTheme.Surface;
                KeepCurrent.ForeColor=DialogTheme.Accent;
                SetAll.BackColor=DialogTheme.Background; SetAll.ForeColor=DialogTheme.Muted;
            }
            PresetName.TextChanged+=delegate { ValidatePreset(); };
            ValidatePreset();
            Disposed+=delegate { menu.Dispose(); tip.Dispose(); };
        }
        void DrawMonitor(object sender,DrawItemEventArgs e) {
            var display=(PresetDisplay)Displays.Items[e.Index];
            bool selected=(e.State&DrawItemState.Selected)!=0;
            bool contrast=SystemInformation.HighContrast;
            var g=e.Graphics;
            Color bg=contrast?e.BackColor:selected?DialogTheme.Selection:DialogTheme.Surface;
            Color text=contrast?e.ForeColor:DialogTheme.Text;
            Color muted=contrast?text:selected?Color.FromArgb(193,227,217):DialogTheme.Muted;
            int inset=DialogTheme.ColumnInset(e.Font.Height);
            int side=e.Font.Height+2,left=e.Bounds.Left+inset,top=e.Bounds.Top+(e.Bounds.Height-side)/2;
            g.Clear(Displays.BackColor);
            g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            if(selected) using(var shape=DialogTheme.Round(Rectangle.Inflate(e.Bounds,0,-2),side/4f))
            using(var fill=new SolidBrush(bg)) g.FillPath(fill,shape);
            Color ink=contrast?text:selected?DialogTheme.Accent:muted;
            using(var pen=new Pen(ink,Math.Max(1,side/14f))) {
                var screen=new RectangleF(left+1,top+side*.12f,side-2,side*.6f);
                using(var outline=DialogTheme.Round(screen,side*.08f)) g.DrawPath(pen,outline);
                float y=screen.Bottom+side*.16f;
                if(display.BuiltIn) g.DrawLine(pen,left-1,y,left+side+1,y);
                else {
                    g.DrawLine(pen,left+side*.5f,screen.Bottom,left+side*.5f,y);
                    g.DrawLine(pen,left+side*.27f,y,left+side*.73f,y);
                }
            }
            int x=left+side+inset;
            var line=new Rectangle(x,e.Bounds.Top+e.Bounds.Height/2-e.Font.Height,e.Bounds.Right-x-inset,e.Font.Height);
            using(var nameFont=new Font("Segoe UI Semibold",e.Font.Size))
                TextRenderer.DrawText(g,display.Label,nameFont,line,text,DialogTheme.ColumnText);
            line.Y+=line.Height+2;
            TextRenderer.DrawText(g,display.Status,e.Font,line,muted,DialogTheme.ColumnText);
            if((e.State&DrawItemState.Focus)!=0) e.DrawFocusRectangle();
        }
        void ChangeAction(object sender,EventArgs args) {
            if(updating || !((RadioButton)sender).Checked || Selected==null) return;
            Selected.Included=!LeaveUnchanged.Checked;
            if(Selected.Included) Selected.Enabled=HdrOn.Checked;
            brightness.Visible=HdrOn.Checked;
            Displays.Invalidate(Displays.GetItemRectangle(Displays.SelectedIndex));
            ValidatePreset();
        }
        void SetAllDisplays(bool include,bool? enabled) {
            foreach(PresetDisplay item in Displays.Items) {
                item.Included=include;
                if(enabled.HasValue) item.Enabled=enabled.Value;
            }
            Displays.Invalidate();
            ShowDisplay();
        }
        void ShowDisplay() {
            var d=Selected;
            details.Visible=d!=null;
            if(d==null) return;
            updating=true;
            (d.Included?(d.Enabled?HdrOn:HdrOff):LeaveUnchanged).Checked=true;
            brightness.Visible=HdrOn.Checked;
            Percent.Text=d.Percent;
            updating=false;
            UpdateSlider();
            ValidatePreset();
        }
        void UpdateSlider() {
            decimal value;
            bool empty=String.IsNullOrWhiteSpace(Percent.Text);
            KeepCurrent.Visible=!empty;
            unchanged.Visible=empty;
            Slider.Preview=empty;
            Slider.Invalidate();
            if(!Selected.ReadPercent(out value)) return;
            updating=true;
            Slider.Value=(int)Math.Round(value);
            updating=false;
        }
        void Step(int delta) {
            decimal value;
            if(!Selected.ReadPercent(out value)) value=Selected.Current;
            Percent.Text=Math.Max(0,Math.Min(100,value+delta)).ToString("0.##");
        }
        void ValidatePreset() {
            bool any=false;
            foreach(PresetDisplay item in Displays.Items) {
                if(!item.Included) continue;
                any=true;
                decimal number;
                if(item.Enabled && !item.ReadPercent(out number)) {
                    status.Text="Enter an SDR brightness from 0 to 100% for "+item.Label+".";
                    save.Enabled=false;
                    return;
                }
            }
            status.Text=Displays.Items.Count==0?"No HDR monitors available.":!any?"Choose HDR on or off for at least one monitor.":"";
            save.Enabled=any && !String.IsNullOrWhiteSpace(PresetName.Text);
        }
        public void AddDisplay(string key,string label,bool include,bool enabled,int? level,int? current,bool builtIn) {
            var item=new PresetDisplay {Key=key,Label=label,Included=include,Enabled=enabled,BuiltIn=builtIn,
                Percent=level.HasValue?((level.Value-1000)/50m).ToString("0.##"):"",
                Current=current>=1000 && current<=6000?(current.Value-1000)/50m:50m};
            Displays.Items.Add(item);
            SetAll.Visible=Displays.Items.Count>1;
            if(Displays.SelectedIndex<0) Displays.SelectedIndex=0;
            else ValidatePreset();
        }
    }
    public sealed class ShortcutForm : DialogForm {
        public readonly CheckBox Ctrl=new DialogCheckBox(),Alt=new DialogCheckBox(),Shift=new DialogCheckBox(),Win=new DialogCheckBox();
        public readonly DialogComboBox Key=new DialogComboBox(),Action=new DialogComboBox(),Preset=new DialogComboBox();
        public readonly CheckedListBox Targets=new DialogCheckedListBox();
        public ShortcutForm() {
            ProfileUi.Initialize(this,"Keyboard shortcut",600,430);
            var checks=new CheckBox[]{Ctrl,Alt,Shift,Win}; var names=new string[]{"Ctrl","Alt","Shift","Win"};
            for(int i=0;i<4;i++) { checks[i].Text=names[i]; checks[i].SetBounds(16+i*95,20,90,28); Controls.Add(checks[i]); }
            Key.Location=new Point(410,20);
            for(int i=65;i<=90;i++) Key.Items.Add((Keys)i);
            for(int i=112;i<=123;i++) Key.Items.Add((Keys)i);
            for(int i=48;i<=57;i++) Key.Items.Add((Keys)i);
            Key.SelectedIndex=0;
            Controls.Add(ProfileUi.Label("Action",16,70)); Action.Location=new Point(210,68);
            Action.Items.AddRange(new object[]{"Enable HDR","Disable HDR","Toggle HDR","Apply preset"}); Action.SelectedIndex=0;
            Controls.Add(ProfileUi.Label("Preset",16,112)); Preset.Location=new Point(210,110);
            Action.MinimumSize=Preset.MinimumSize=new Size(160,0);
            Controls.Add(ProfileUi.Label("Monitors",16,155)); Targets.SetBounds(210,153,370,155); Targets.CheckOnClick=true;
            Action.SelectedIndexChanged+=delegate { Preset.Enabled=Action.SelectedIndex==3; Targets.Enabled=Action.SelectedIndex!=3; };
            Preset.Enabled=false;
            var note=ProfileUi.Label("No monitor selection means all active HDR monitors.\r\nUnavailable shortcuts are reported when you save.",16,320,564); note.Height=48; Controls.Add(note);
            var save=ProfileUi.Button("Save",ButtonIcon.Save,360,376); save.DialogResult=DialogResult.OK;
            var cancel=ProfileUi.Button("Cancel",ButtonIcon.Close,475,376); cancel.DialogResult=DialogResult.Cancel;
            Controls.AddRange(new Control[]{Key,Action,Preset,Targets,save,cancel}); AcceptButton=save; CancelButton=cancel; ProfileUi.AddHeader(this,"Keyboard shortcut","Choose a key combination and the action it runs."); ProfileUi.Theme(this);
            Load+=delegate {
                Preset.MaximumSize=new Size(Targets.Width,0);
                Preset.FitItems();
                ProfileUi.ScrollOversizedEditor(this);
            };
        }
        public int Modifiers { get { return (Alt.Checked?1:0)|(Ctrl.Checked?2:0)|(Shift.Checked?4:0)|(Win.Checked?8:0); }
            set { Alt.Checked=(value&1)!=0; Ctrl.Checked=(value&2)!=0; Shift.Checked=(value&4)!=0; Win.Checked=(value&8)!=0; } }
        public static string ModifierText(int value) { return (((value&2)!=0?"Ctrl+":"")+((value&1)!=0?"Alt+":"")+((value&4)!=0?"Shift+":"")+((value&8)!=0?"Win+":"")).TrimEnd('+'); }
        public void AddTarget(string key,string label,bool selected) { Targets.Items.Add(new DisplayChoice(key,label),selected); }
        public void AddPreset(string id,string label) { Preset.Items.Add(new DisplayChoice(id,label)); }
        public string[] SelectedTargets() { var keys=new List<string>(); foreach(DisplayChoice item in Targets.CheckedItems) keys.Add(item.Key); return keys.ToArray(); }
    }
    public sealed class ProfileSettingsForm : DialogForm, IMessageFilter {
        sealed class AliasCell : DataGridViewTextBoxCell {
            public override void PositionEditingControl(bool setLocation,bool setSize,Rectangle cellBounds,Rectangle cellClip,
                DataGridViewCellStyle cellStyle,bool singleVerticalBorderAdded,bool singleHorizontalBorderAdded,
                bool isFirstDisplayedColumn,bool isFirstDisplayedRow) {
                var style=new DataGridViewCellStyle(cellStyle);
                var padding=style.Padding;
                // TextRenderer reserves a sixth of the line height for glyph overhang.
                // The left-aligned grid editor already adds three pixels of its own.
                int lineHeight=TextRenderer.MeasureText("Mg",style.Font,Size.Empty,TextFormatFlags.SingleLine|TextFormatFlags.NoPadding).Height;
                padding.Left+=(int)Math.Ceiling(lineHeight/6.0)-3;
                style.Padding=padding;
                base.PositionEditingControl(setLocation,setSize,cellBounds,cellClip,style,singleVerticalBorderAdded,
                    singleHorizontalBorderAdded,isFirstDisplayedColumn,isFirstDisplayedRow);
                if(setSize) DataGridView.EditingControl.Height=lineHeight;
            }
        }
        public readonly DialogComboBox ExitPolicy=new DialogComboBox();
        public readonly DataGridView Monitors;
        public readonly DialogListView Presets=new DialogListView(),Shortcuts=new DialogListView();
        public readonly Button AddPresetButton=new DialogButton(ButtonIcon.Add) {Text="Add preset"},
            AddShortcutButton=new DialogButton(ButtonIcon.Add) {Text="Add shortcut"};
        public readonly ToolStripMenuItem EditPreset=new ToolStripMenuItem("Edit preset"),DeletePreset=new ToolStripMenuItem("Delete preset"),
            EditShortcut=new ToolStripMenuItem("Edit shortcut"),DeleteShortcut=new ToolStripMenuItem("Delete shortcut");
        public readonly Button CopyDiagnosticsButton=new DialogButton(ButtonIcon.Copy) {Text="Copy diagnostics"};
        internal bool DataLoaded { get; private set; }
        internal void SetDataLoaded(bool loaded) {
            DataLoaded=loaded;
            ExitPolicy.Enabled=Monitors.Enabled=Presets.Enabled=Shortcuts.Enabled=loaded;
            AddPresetButton.Enabled=AddShortcutButton.Enabled=CopyDiagnosticsButton.Enabled=loaded;
            UpdateSelectionButtons();
        }
        void UpdateSelectionButtons() {
            EditPreset.Enabled=DeletePreset.Enabled=DataLoaded && Presets.SelectedIndices.Count==1;
            EditShortcut.Enabled=DeleteShortcut.Enabled=DataLoaded && Shortcuts.SelectedIndices.Count==1;
        }
        readonly SaveStatusLabel diagnosticsStatus;
        Font aliasEditorFont;
        public ProfileSettingsForm() : this(null) { SetDataLoaded(true); }
        internal ProfileSettingsForm(Panel footer) {
            ProfileUi.Initialize(this,"Profiles and shortcuts",880,footer==null?660:660-SettingsFooterHeight);
            AddPresetButton.Bounds=AddShortcutButton.Bounds=new Rectangle(ClientSize.Width-144,34,144,38);
            AddPresetButton.Anchor=AddShortcutButton.Anchor=AnchorStyles.Top|AnchorStyles.Right;
            var descriptions=new[]{
                "Choose what happens after a game exits and name your monitors.",
                "Save each monitor's HDR state and SDR brightness. Double-click a preset to apply it.",
                "Create keyboard shortcuts to control HDR on selected monitors or apply a preset."
            };
            var caption=DialogTheme.AddSettingsHeader(this,Text,descriptions[0]);
            caption.Width=AddPresetButton.Left-SettingsMargin;
            var tabs=new DialogTabs {Bounds=new Rectangle(0,80,ClientSize.Width,660-SettingsFooterHeight-80),Anchor=AnchorStyles.Top|AnchorStyles.Bottom|AnchorStyles.Left|AnchorStyles.Right};
            var general=new DialogTabs.Page("Automation and monitors",ButtonIcon.Monitor);
            var presets=new DialogTabs.Page("Presets",ButtonIcon.List);
            var shortcuts=new DialogTabs.Page("Keyboard shortcuts",ButtonIcon.Keyboard);
            tabs.SelectedIndexChanged+=delegate {
                caption.Text=descriptions[tabs.SelectedIndex];
                AddPresetButton.Visible=tabs.SelectedIndex==1;
                AddShortcutButton.Visible=tabs.SelectedIndex==2;
            };
            tabs.TabPages.AddRange(new Panel[]{general,presets,shortcuts});
            general.Controls.Add(ProfileUi.Label("Default after game exit",0,14,160));
            ExitPolicy.Location=new Point(160,6);
            ExitPolicy.Items.AddRange(new object[]{"Return to SDR","Restore previous state"});
            var note=ProfileUi.Label("Manual changes take precedence until the relevant game session ends.\r\nMonitor aliases appear in the tray and editors. Disconnected monitors keep their saved settings.",0,50,general.ClientSize.Width);
            note.Height=60; note.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right; general.Controls.Add(note);
            Monitors=ProfileUi.Grid(0,117,general.ClientSize.Width,general.ClientSize.Height-117);
            Monitors.Columns.Add(new DataGridViewTextBoxColumn{Name="Monitor",HeaderText="Monitor",ReadOnly=true});
            Monitors.Columns.Add(new DataGridViewTextBoxColumn{CellTemplate=new AliasCell(),Name="Alias",HeaderText="Alias",MaxInputLength=80});
            Monitors.EditingControlShowing+=SetAliasEditorFont;
            Monitors.CellBeginEdit+=delegate { Application.AddMessageFilter(this); };
            Monitors.CellEndEdit+=delegate { Application.RemoveMessageFilter(this); };
            // Hiding the grid can discard its active editor before VisibleChanged fires.
            tabs.SelectedIndexChanging+=CommitAlias;
            general.Controls.AddRange(new Control[]{ExitPolicy,Monitors});
            AddProfileList(presets,Presets,AddPresetButton,EditPreset,DeletePreset);
            AddProfileList(shortcuts,Shortcuts,AddShortcutButton,EditShortcut,DeleteShortcut);
            if(footer==null) { footer=CreateSettingsFooter(); footer.TabIndex=3; }
            diagnosticsStatus=AddFooterAction(footer,CopyDiagnosticsButton,"DiagnosticsStatus");
            AddPresetButton.TabIndex=0; AddShortcutButton.TabIndex=1; tabs.TabIndex=2;
            Controls.AddRange(new Control[]{AddPresetButton,AddShortcutButton,tabs}); ProfileUi.Theme(this);
        }
        internal void CommitAlias() {
            if(Monitors.IsCurrentCellInEditMode) Monitors.EndEdit();
        }
        void AddProfileList(Panel page,DialogListView list,Button add,ToolStripMenuItem edit,ToolStripMenuItem delete) {
            list.Dock=DockStyle.Fill;
            list.View=View.Details; list.FullRowSelect=true; list.MultiSelect=false; list.HideSelection=false; list.Columns.Add("Name",680);
            list.AccessibleName=page.Text;
            list.SelectedIndexChanged+=delegate { UpdateSelectionButtons(); };
            var menu=new ContextMenuStrip { Renderer=new TrayMenuRenderer(),ShowImageMargin=false,Font=Font };
            menu.Items.AddRange(new ToolStripItem[]{edit,delete});
            menu.Opening+=delegate(object sender,System.ComponentModel.CancelEventArgs e) { e.Cancel=list.SelectedIndices.Count!=1; };
            TrayMenuTheme.ApplyCorners(menu);
            list.ContextMenuStrip=menu;
            list.Disposed+=delegate { menu.Dispose(); };
            page.Controls.Add(list);
            list.SetListActions(add,edit,delete);
        }
        void SetAliasEditorFont(object sender,DataGridViewEditingControlShowingEventArgs e) {
            // Let the cell reserve the whole rendered line, including descenders.
            e.Control.AutoSize=false;
            // The cell's TextRenderer rounds fractional pixel heights up. The native
            // text box rounds to the nearest pixel when given the same point size.
            var font=e.CellStyle.Font;
            using(var graphics=Monitors.CreateGraphics()) {
                float height=(float)Math.Ceiling(font.SizeInPoints*graphics.DpiY/72f);
                var previous=aliasEditorFont;
                aliasEditorFont=new Font(font.FontFamily,height,font.Style,GraphicsUnit.Pixel,font.GdiCharSet,font.GdiVerticalFont);
                e.CellStyle.Font=aliasEditorFont;
                if(previous!=null) previous.Dispose();
            }
        }
        public void SetDiagnosticsCopied(bool copied) {
            if(copied) diagnosticsStatus.ShowConfirmation("\u2713 Copied to clipboard",3000);
            else diagnosticsStatus.ClearFeedback();
        }
        bool IMessageFilter.PreFilterMessage(ref Message message) {
            // Labels and empty grid space can receive clicks without moving keyboard focus.
            const int LeftDown=0x0201,RightDown=0x0204,MiddleDown=0x0207,NonClientLeftDown=0x00a1;
            if(message.Msg==LeftDown || message.Msg==RightDown || message.Msg==MiddleDown || message.Msg==NonClientLeftDown) {
                var editor=Monitors.EditingControl;
                if(editor!=null && message.HWnd!=editor.Handle) Monitors.EndEdit();
            }
            return false;
        }
        protected override void Dispose(bool disposing) {
            if(disposing) Application.RemoveMessageFilter(this);
            base.Dispose(disposing);
            if(disposing && aliasEditorFont!=null) { aliasEditorFont.Dispose(); aliasEditorFont=null; }
        }
        public void AddMonitor(MonitorAlias monitor) {
            string name=String.IsNullOrEmpty(monitor.ModelName) ? "Monitor "+monitor.Key.Substring(0,8) : monitor.ModelName;
            int i=Monitors.Rows.Add(monitor.Disconnected ? name+" (disconnected)" : name,monitor.Alias);
            Monitors.Rows[i].Tag=monitor;
        }
        public void AddPreset(string id,string name) { var item=new ListViewItem(name); item.Tag=id; Presets.Items.Add(item); }
        public void AddShortcut(string id,string name) { var item=new ListViewItem(name); item.Tag=id; Shortcuts.Items.Add(item); }
        public void SetProfileLists(DisplayChoice[] presets,DisplayChoice[] shortcuts) {
            Presets.Items.Clear();
            foreach(var p in presets) AddPreset(p.Key,p.Label);
            Shortcuts.Items.Clear();
            foreach(var s in shortcuts) AddShortcut(s.Key,s.Label);
            UpdateSelectionButtons(); // Items.Clear() can skip SelectedIndexChanged.
        }
    }
    public sealed class MonitorAlias {
        public string Key,ModelName,Alias;
        public bool Disconnected;
    }
    public sealed class GeneralSettingsEdit {
        public int ExitPolicy;
        public MonitorAlias[] Monitors;
    }
    // Data crossing between the settings STA and the tray never contains WinForms controls.
    public sealed class MonitorBrightness {
        public string Name,DisplayId,PreferenceKey,Mode,Status,Runtime,HdrColorProfile;
        public uint Level,CurrentLevel,LastUsedLevel,DayLevel,NightLevel;
        public int DayStart,NightStart;
        public bool Restore,Enforce,Busy,Saving,LevelEdited,HdrOff;
        public Guid EditId;
        public static MonitorBrightness Capture(SdrBrightnessForm form) {
            return new MonitorBrightness {
                DisplayId=form.DisplayId,PreferenceKey=form.PreferenceKey,Level=form.SelectedLevel,EditId=form.EditId,
                Restore=form.Restore.Checked,Enforce=form.Enforce.Checked,
                LevelEdited=form.LevelEdited,Mode=form.SwitchingMode,DayLevel=form.DayLevel,NightLevel=form.NightLevel,
                DayStart=(int)form.DayStart.Value.TimeOfDay.TotalMinutes,NightStart=(int)form.NightStart.Value.TimeOfDay.TotalMinutes
            };
        }
        public void Refresh(SdrBrightnessForm editor) {
            if(CurrentLevel!=0) editor.InitializeLevel(CurrentLevel);
            editor.SetReadoutLevel(CurrentLevel!=0 ? CurrentLevel : LastUsedLevel);
            editor.Runtime.Text=Runtime;
            editor.RefreshAvailability(CurrentLevel!=0,Busy,Status,HdrOff);
        }
    }

    public sealed class SettingsForm : DialogForm {
        public readonly DialogTabs Sections=new DialogTabs();
        public readonly GameListsForm Games;
        public readonly ProfileSettingsForm Profiles;
        internal readonly SaveOverlay SaveStatus=new SaveOverlay();
        public readonly DialogComboBox DisplayPicker=new DialogComboBox();
        public SdrBrightnessForm Brightness { get; private set; }
        public string ActiveBrightnessId { get { return Sections.SelectedIndex==0 && Brightness!=null ? Brightness.DisplayId : null; } }
        internal event Action<string,object> Command;
        readonly Panel brightnessBody=new Panel {Dock=DockStyle.Fill};
        readonly Label empty=DialogTheme.Caption("",24,20,640,60);
        MonitorBrightness[] displays=new MonitorBrightness[0];
        string selectedId;
        bool updatingPicker;
        Size pageSize;
        int minimumFooterWidth;
        bool resizing;
        readonly Panel footer;
        internal readonly DialogCheckBox StartWithWindows=new DialogCheckBox {Name="StartWithWindows",Text="Start with Windows",Enabled=false};
        internal readonly Panel AutomaticOffNotice;
        internal readonly DialogButton EnableAutomatic=new DialogButton(ButtonIcon.Play) {Text="Enable auto-switching",Dock=DockStyle.Right,Width=182};
        readonly Label hdrStatus=new Label {Text="HDR is off.",TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
        readonly Label hdrProfileCaption=new Label {Text="HDR profile:",TextAlign=ContentAlignment.BottomLeft,UseCompatibleTextRendering=false};
        readonly ToolTip hdrProfileTip=new ToolTip();
        readonly LinkLabel hdrProfileLink=new LinkLabel {TextAlign=ContentAlignment.MiddleLeft,UseCompatibleTextRendering=false,
            AutoEllipsis=true,UseMnemonic=false,LinkBehavior=LinkBehavior.AlwaysUnderline,TabIndex=2};
        readonly DialogButton enableHdr=new DialogButton(ButtonIcon.EnableHdr) {Text="Enable HDR",TabIndex=0};
        readonly DialogButton disableHdr=new DialogButton(ButtonIcon.DisableHdr) {Text="Disable HDR",TabIndex=1};
        readonly string settingsKey;
        const string PlacementValue="SettingsWindowPlacement";
        const string ActiveTabValue="SettingsActiveTab";
        const string NotificationsValue="ShowNotifications";

        public static bool NotificationsEnabled(string settingsKey) {
            return settingsKey==null || !Equals(Registry.GetValue(settingsKey,NotificationsValue,1),0);
        }

        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window,int message,IntPtr wParam,IntPtr lParam);
        [StructLayout(LayoutKind.Sequential)] struct NativeRect {
            public int Left,Top,Right,Bottom;
        }
        [StructLayout(LayoutKind.Sequential)] struct NcCalcSize {
            public NativeRect NewClient,OldWindow,OldClient;
        }
        // When the origin moves, Windows can present the title bar and child windows
        // at different sizes. Submit the caption and the newly laid out controls
        // together at their screen position, independent of the moving client.
        sealed class ResizeLayer : NativeWindow {
            [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr window,IntPtr dc,uint flags);
            [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr window,IntPtr screen,ref Point position,
                ref Size size,IntPtr source,ref Point origin,int colorKey,IntPtr blend,int flags);
            [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window,int command);
            [DllImport("gdi32.dll")] static extern bool SetViewportOrgEx(IntPtr dc,int x,int y,IntPtr previous);
            Bitmap caption;
            int inset;

            internal bool Open(SettingsForm owner) {
                // PrintWindow can return the previous desktop frame during a move.
                // Take only the caption, once, while the window is still stationary.
                var client=owner.PointToScreen(Point.Empty);
                int height=client.Y-owner.Top;
                if(height<=0) return false;
                inset=client.X-owner.Left;
                caption=new Bitmap(owner.Width,height);
                using(var graphics=Graphics.FromImage(caption)) {
                    var dc=graphics.GetHdc();
                    try { if(!PrintWindow(owner.Handle,dc,2 /* PW_RENDERFULLCONTENT */)) return false; }
                    finally { graphics.ReleaseHdc(dc); }
                }
                try {
                    // An owned popup would be cloaked along with the real window.
                    CreateHandle(new CreateParams {
                        Style=unchecked((int)0x80000000), // WS_POPUP
                        ExStyle=0x080800a0 // NOACTIVATE | LAYERED | TOOLWINDOW | TRANSPARENT
                    });
                } catch(System.ComponentModel.Win32Exception) { return false; }
                DisableWindowTransitions(Handle);
                if(!Present(owner)) return false;
                ShowWindow(Handle,4); // SW_SHOWNOACTIVATE
                return true;
            }
            void DrawCaption(Graphics g,int width,int height) {
                // Preserve the icon and buttons at their respective edges. Only
                // the blank part between them changes width during a drag.
                int span=Math.Min(width,caption.Width-2*inset);
                int left=span/2,right=span-left;
                if(width>span) {
                    using(var brush=new SolidBrush(caption.GetPixel(caption.Width/2,caption.Height/2)))
                        g.FillRectangle(brush,left,0,width-span,height);
                }
                g.DrawImage(caption,new Rectangle(0,0,left,height),inset,0,left,caption.Height,GraphicsUnit.Pixel);
                g.DrawImage(caption,new Rectangle(width-right,0,right,height),caption.Width-inset-right,0,right,caption.Height,GraphicsUnit.Pixel);
            }
            internal bool Present(SettingsForm owner) {
                var client=owner.RectangleToScreen(owner.ClientRectangle);
                var position=new Point(client.Left,owner.Top);
                var size=new Size(client.Width,client.Bottom-position.Y);
                int height=client.Top-position.Y;
                if(height<=0 || client.Width<=0 || client.Height<=0) return false;
                using(var target=owner.CreateGraphics())
                using(var frame=BufferedGraphicsManager.Current.Allocate(target,new Rectangle(Point.Empty,size))) {
                    var g=frame.Graphics;
                    g.Clear(owner.BackColor);
                    DrawCaption(g,size.Width,height);
                    var dc=g.GetHdc();
                    try {
                        const int WM_PRINT=0x0317,printFlags=0x001e; // NONCLIENT | CLIENT | ERASEBKGND | CHILDREN
                        foreach(var panel in new Control[]{owner.Sections.Parent,owner.footer}) {
                            SetViewportOrgEx(dc,panel.Left,height+panel.Top,IntPtr.Zero);
                            SendMessage(panel.Handle,WM_PRINT,dc,new IntPtr(printFlags));
                        }
                        SetViewportOrgEx(dc,0,0,IntPtr.Zero);
                        var origin=Point.Empty;
                        return UpdateLayeredWindow(Handle,IntPtr.Zero,ref position,ref size,dc,ref origin,0,IntPtr.Zero,4 /* ULW_OPAQUE */);
                    } finally { g.ReleaseHdc(dc); }
                }
            }
            internal void Close() {
                if(Handle!=IntPtr.Zero) DestroyHandle();
                if(caption!=null) { caption.Dispose(); caption=null; }
            }
        }
        readonly ResizeLayer resizeLayer=new ResizeLayer();
        protected override CreateParams CreateParams {
            get {
                var parameters=base.CreateParams;
                parameters.ClassStyle|=0x0003; // CS_HREDRAW | CS_VREDRAW
                if(resizing) parameters.ExStyle|=0x02000000; // WS_EX_COMPOSITED
                return parameters;
            }
        }
        void SetResizing(bool value) {
            resizing=value;
            DoubleBuffered=!value;
            UpdateStyles();
            if(!value) EndPreview();
        }
        void EndPreview() {
            if(resizeLayer.Handle==IntPtr.Zero) return;
            try { RedrawWindow(Handle,IntPtr.Zero,IntPtr.Zero,0x0585); } // Repaint frame and children before revealing.
            finally {
                Cloak(false);
                DwmFlush();
                resizeLayer.Close();
            }
        }
        protected override void OnHandleDestroyed(EventArgs e) {
            resizeLayer.Close();
            base.OnHandleDestroyed(e);
        }
        protected override void WndProc(ref Message m) {
            const int WM_NCCALCSIZE=0x0083;
            base.WndProc(ref m);
            if(!resizing || m.Msg!=WM_NCCALCSIZE || m.WParam==IntPtr.Zero || IsCloaked || resizeLayer.Handle!=IntPtr.Zero) return;
            var bounds=(NcCalcSize)m.GetLParam(typeof(NcCalcSize));
            var next=bounds.NewClient;
            if(next.Left==bounds.OldClient.Left && next.Top==bounds.OldClient.Top) return;
            if(next.Right-next.Left==ClientSize.Width && next.Bottom-next.Top==ClientSize.Height) return;
            // Cover the original frame before Windows moves the live form. It
            // keeps native mouse capture and continues to lay out every size.
            try {
                if(resizeLayer.Open(this)) {
                    DwmFlush();
                    Cloak(true);
                }
            } finally { if(!IsCloaked) resizeLayer.Close(); }
        }
        protected override void OnResize(EventArgs e) {
            if(!resizing) { base.OnResize(e); return; }
            if(resizeLayer.Handle!=IntPtr.Zero) {
                bool updated=false;
                try {
                    base.OnResize(e);
                    updated=resizeLayer.Present(this);
                } finally { if(!updated) EndPreview(); }
                return;
            }
            const int WM_SETREDRAW=0x000b;
            var content=Sections.Parent.Handle;
            SendMessage(content,WM_SETREDRAW,IntPtr.Zero,IntPtr.Zero);
            try { base.OnResize(e); }
            finally { SendMessage(content,WM_SETREDRAW,new IntPtr(1),IntPtr.Zero); }
            Refresh();
            RedrawWindow(Handle,IntPtr.Zero,IntPtr.Zero,0x0180); // ALLCHILDREN | UPDATENOW
        }

        public SettingsForm() : this(@"HKEY_CURRENT_USER\Software\HdrContextMenu") { }
        internal SettingsForm(string settingsKey) {
            this.settingsKey=settingsKey;
            ProfileUi.Initialize(this,"HDR Control settings",904,664);
            MaximizeBox=false;
            Padding=new Padding(SettingsMargin,SettingsMargin,SettingsMargin,0);
            footer=CreateSettingsFooter();
            var close=(Control)CancelButton;
            var notifications=new DialogCheckBox {Name=NotificationsValue,Text="Show notifications",Checked=NotificationsEnabled(settingsKey),
                Bounds=new Rectangle(close.Left-158,close.Top,154,close.Height),Anchor=close.Anchor};
            StartWithWindows.SetBounds(notifications.Left-166,notifications.Top,164,notifications.Height);
            StartWithWindows.Anchor=notifications.Anchor;
            StartWithWindows.Click+=delegate {
                StartWithWindows.Enabled=false;
                Request("SetStartup",StartWithWindows.Checked);
            };
            notifications.Click+=delegate {
                if(settingsKey==null) return;
                try { Registry.SetValue(settingsKey,NotificationsValue,notifications.Checked?1:0,RegistryValueKind.DWord); }
                catch(Exception ex) {
                    if(!(ex is UnauthorizedAccessException || ex is System.Security.SecurityException || ex is IOException)) throw;
                    notifications.Checked=!notifications.Checked;
                    using(var message=new DialogMessageForm("Could not save the notification preference.",MessageBoxButtons.OK))
                        message.ShowDialog(this);
                }
            };
            var actionSpace=new Size(StartWithWindows.Left,footer.Height);
            var brightnessActions=new Panel {Size=actionSpace,Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right,TabIndex=0};
            enableHdr.Bounds=disableHdr.Bounds=new Rectangle(0,notifications.Top,122,notifications.Height);
            int statusLeft=enableHdr.Right+12;
            hdrStatus.SetBounds(statusLeft,notifications.Top,actionSpace.Width-statusLeft-8,notifications.Height);
            hdrProfileCaption.SetBounds(statusLeft,0,hdrStatus.Width,hdrStatus.Top+hdrStatus.Height/2);
            hdrStatus.Anchor=hdrProfileCaption.Anchor=hdrProfileLink.Anchor=brightnessActions.Anchor;
            brightnessActions.Controls.AddRange(new Control[]{enableHdr,disableHdr,hdrStatus,hdrProfileCaption,hdrProfileLink});
            var gameActions=new Panel {Size=actionSpace,Anchor=brightnessActions.Anchor,Visible=false,TabIndex=0};
            var profileActions=new Panel {Size=actionSpace,Anchor=gameActions.Anchor,Visible=false};
            profileActions.TabIndex=0;
            StartWithWindows.TabIndex=1;
            notifications.TabIndex=2;
            close.TabIndex=3;
            footer.Controls.AddRange(new Control[]{brightnessActions,gameActions,profileActions,StartWithWindows,notifications});
            Games=new GameListsForm(gameActions,settingsKey); Profiles=new ProfileSettingsForm(profileActions);
            Controls.Add(SaveStatus);
            ClientSizeChanged+=delegate { if(SaveStatus.Visible) SaveStatus.CenterOnWindow(); };
            var content=new Panel {Dock=DockStyle.Fill,AutoScroll=true,TabIndex=0};
            footer.TabIndex=1;
            Sections.Size=new Size(ClientSize.Width-Padding.Horizontal,ClientSize.Height-Padding.Vertical-footer.Height);
            content.Controls.Add(Sections); Controls.Add(content); content.BringToFront();
            ResizeBegin+=delegate { SetResizing(true); };
            ResizeEnd+=delegate { SetResizing(false); };
            Load+=delegate {
                minimumFooterWidth=Width-StartWithWindows.Left+Games.CommunityUpdateStatus.Right;
                // Dock to the scrollable display area so a vertical scrollbar
                // reduces the page width without also forcing a horizontal bar.
                pageSize=new Size(Sections.Width-SystemInformation.VerticalScrollBarWidth,Sections.Height);
                Sections.Dock=DockStyle.Fill;
                if(minimumFooterWidth>Screen.FromControl(this).WorkingArea.Width) {
                    int rowHeight=close.Bottom;
                    footer.Height+=rowHeight;
                    close.Top+=rowHeight;
                    StartWithWindows.Top=notifications.Top=close.Top;
                    brightnessActions.Width=gameActions.Width=profileActions.Width=footer.ClientSize.Width;
                }
                RestoreWindowPreferences();
                LocationChanged+=delegate { UpdateResizeLimit(); };
                // Create the native controls normally, then hide the first paint even if the cloak is lost.
                Opacity=0;
            };
            var brightness=new DialogTabs.Page("SDR brightness",ButtonIcon.Brightness);
            var games=new DialogTabs.Page("Game lists",ButtonIcon.Game);
            var profiles=new DialogTabs.Page("Profiles and shortcuts",ButtonIcon.Equalizer);
            Sections.TabPages.AddRange(new Panel[]{brightness,games,profiles});
            var displayBar=new Panel {Dock=DockStyle.Top,Height=80,Width=brightness.ClientSize.Width};
            DialogTheme.AddSettingsHeader(displayBar,brightness.Text,"Adjust SDR content brightness and scheduling for the selected HDR display.");
            DisplayPicker.MinimumSize=new Size(180,0);
            DisplayPicker.MaximumSize=new Size(338,0);
            DisplayPicker.Location=new Point(displayBar.Width-DisplayPicker.Width,6);
            var displayLabel=ProfileUi.Label("Display",DisplayPicker.Left-64,14,64);
            displayLabel.Anchor=AnchorStyles.Top|AnchorStyles.Right;
            displayBar.Controls.Add(displayLabel);
            DisplayPicker.AccessibleName="Display for SDR brightness";
            DisplayPicker.Anchor=AnchorStyles.Top|AnchorStyles.Right;
            displayBar.Controls.Add(DisplayPicker);
            displayBar.Layout+=delegate {
                DisplayPicker.Left=displayBar.ClientSize.Width-DisplayPicker.Width;
                displayLabel.Left=DisplayPicker.Left-displayLabel.Width;
            };
            brightnessBody.Controls.Add(empty);
            brightness.Controls.Add(brightnessBody); brightness.Controls.Add(displayBar);
            DialogTheme.Apply(this);
            if(!SystemInformation.HighContrast) {
                hdrStatus.ForeColor=Color.FromArgb(255,215,138);
                hdrProfileLink.LinkColor=DialogTheme.Accent;
                hdrProfileLink.ActiveLinkColor=DialogTheme.Text;
            }
            AutomaticOffNotice=AddNotice(games,"Auto-switching is off. Game detection is paused.",EnableAutomatic);
            enableHdr.Click+=delegate { RequestHdrChange("EnableHdr"); };
            disableHdr.Click+=delegate { RequestHdrChange("DisableHdr"); };
            hdrProfileLink.LinkClicked+=delegate { Request("ColorProfileSettings",selectedId); };
            hdrProfileLink.Disposed+=delegate { hdrProfileTip.Dispose(); };
            Games.Embed(games); Profiles.Embed(profiles);
            Games.BringToFront();
            EnableAutomatic.Click+=delegate {
                EnableAutomatic.Enabled=false;
                Request("EnableAutomatic",null);
            };
            Games.UseCommunityApps.Click+=delegate {
                Games.UseCommunityApps.Enabled=false;
                Request("SetCommunityApps",Games.UseCommunityApps.Checked);
            };
            Profiles.SetDataLoaded(false);
            Sections.SelectedIndexChanged+=delegate {
                brightnessActions.Visible=Sections.SelectedIndex==0;
                gameActions.Visible=Sections.SelectedIndex==1;
                profileActions.Visible=Sections.SelectedIndex==2;
                if(Sections.SelectedIndex!=0 && Brightness!=null) Brightness.CommitEdits();
                SaveStatus.ClearFeedback();
                if(Sections.SelectedIndex==2 && !Profiles.DataLoaded) Request("LoadProfiles",null);
            };
            Profiles.ExitPolicy.SelectedIndexChanged+=delegate { SaveGeneralSettings(); };
            Profiles.Monitors.CellValueChanged+=delegate(object sender,DataGridViewCellEventArgs e) {
                if(e.RowIndex>=0 && e.ColumnIndex==Profiles.Monitors.Columns["Alias"].Index) SaveGeneralSettings();
            };
            Sections.SelectedIndexChanging+=Profiles.CommitAlias;
            Deactivate+=delegate { Profiles.Monitors.EndEdit(); };
            Profiles.CopyDiagnosticsButton.Click+=delegate { Request("CopyDiagnostics",null); };
            Profiles.AddPresetButton.Click+=delegate { Request("NewPreset",""); };
            BindProfileButton(Profiles.EditPreset,"EditPreset",Profiles.Presets);
            BindProfileButton(Profiles.DeletePreset,"DeletePreset",Profiles.Presets);
            Profiles.Presets.ItemActivate+=delegate {
                var selected=Profiles.Presets.SelectedItems;
                if(selected.Count==1) Request("ApplyPreset",(string)selected[0].Tag);
            };
            Profiles.AddShortcutButton.Click+=delegate { Request("NewShortcut",""); };
            BindProfileButton(Profiles.EditShortcut,"EditShortcut",Profiles.Shortcuts);
            BindProfileButton(Profiles.DeleteShortcut,"DeleteShortcut",Profiles.Shortcuts);
            DisplayPicker.SelectedIndexChanged+=delegate {
                if(updatingPicker || DisplayPicker.SelectedIndex<0) return;
                selectedId=displays[DisplayPicker.SelectedIndex].DisplayId;
                RefreshBrightness();
            };
            FormClosing+=delegate {
                if(Brightness!=null) Brightness.CommitEdits();
                Profiles.Monitors.EndEdit(); Games.CommitPendingClicks();
            };
            FormClosed+=delegate {
                if(settingsKey==null || StartPosition==FormStartPosition.Manual) return;
                var bounds=WindowState==FormWindowState.Normal ? Bounds : RestoreBounds;
                try {
                    Registry.SetValue(settingsKey,PlacementValue,new string[]{bounds.X.ToString(),bounds.Y.ToString(),bounds.Height.ToString(),bounds.Width.ToString()},RegistryValueKind.MultiString);
                    Registry.SetValue(settingsKey,ActiveTabValue,Sections.SelectedIndex,RegistryValueKind.DWord);
                } catch(UnauthorizedAccessException) { } catch(System.Security.SecurityException) { } catch(IOException) { }
            };
            SetDisplays(displays);
        }
        static Panel AddNotice(Panel page,string message,DialogButton action) {
            var notice=new Panel {Dock=DockStyle.Top,Height=46,Padding=new Padding(12,5,12,5),Visible=false};
            var label=new Label {Text=message,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,UseCompatibleTextRendering=false};
            notice.Controls.Add(label); notice.Controls.Add(action);
            page.Controls.Add(notice);
            DialogTheme.Apply(notice);
            notice.BackColor=label.BackColor=DialogTheme.Surface;
            label.ForeColor=Color.FromArgb(255,215,138);
            return notice;
        }
        void UpdateResizeLimit() {
            if(pageSize.IsEmpty || Disposing) return;
            var area=Screen.FromControl(this).WorkingArea;
            var previous=Size;
            UpdateResizeLimit(area.Size);
            if(Size!=previous && StartPosition!=FormStartPosition.Manual)
                Location=new Point(Math.Max(area.Left,Math.Min(Left,area.Right-Width)),Math.Max(area.Top,Math.Min(Top,area.Bottom-Height)));
        }
        void UpdateResizeLimit(Size workArea) {
            int height=pageSize.Height;
            if(Brightness!=null) {
                int editorHeight=Brightness.SettingsColumns.Height;
                height=Math.Max(height,Sections.TabPages[0].Top+DisplayPicker.Parent.Bottom+editorHeight);
            }
            var content=(Panel)Sections.Parent;
            content.AutoScrollMinSize=new Size(pageSize.Width,height);
            var minimum=SizeFromClientSize(new Size(pageSize.Width+Padding.Horizontal,height+Padding.Vertical+footer.Height));
            // On a smaller monitor, leave room for the one unavoidable scrollbar.
            if(minimum.Height>workArea.Height) minimum.Width+=SystemInformation.VerticalScrollBarWidth;
            if(minimum.Width>workArea.Width) minimum.Height+=SystemInformation.HorizontalScrollBarHeight;
            minimum.Width=Math.Max(minimum.Width,minimumFooterWidth);
            MinimumSize=new Size(Math.Min(minimum.Width,workArea.Width),Math.Min(minimum.Height,workArea.Height));
        }
        void RestoreWindowPreferences() {
            string[] saved=null;
            int? activeTab=null;
            if(settingsKey!=null && StartPosition!=FormStartPosition.Manual) {
                try {
                    saved=Registry.GetValue(settingsKey,PlacementValue,null) as string[];
                    activeTab=Registry.GetValue(settingsKey,ActiveTabValue,null) as int?;
                }
                catch(UnauthorizedAccessException) { } catch(System.Security.SecurityException) { } catch(IOException) { }
            }
            int x=0,y=0,height=0;
            bool restore=saved!=null && (saved.Length==3 || saved.Length==4) && int.TryParse(saved[0],out x) &&
                int.TryParse(saved[1],out y) && int.TryParse(saved[2],out height) && height>0;
            var area=(restore ? Screen.FromPoint(new Point(x,y)) : Screen.FromControl(this)).WorkingArea;
            int width=Math.Min(Width,area.Width);
            UpdateResizeLimit(area.Size);
            int savedWidth;
            if(restore && saved.Length==4 && int.TryParse(saved[3],out savedWidth) && savedWidth>0)
                width=Math.Max(MinimumSize.Width,Math.Min(savedWidth,area.Width));
            if(!restore) height=Height;
            Size=new Size(width,Math.Max(MinimumSize.Height,Math.Min(height,area.Height)));
            if(StartPosition==FormStartPosition.Manual) return;
            Location=restore
                ? new Point(Math.Max(area.Left,Math.Min(x,area.Right-Width)),Math.Max(area.Top,Math.Min(y,area.Bottom-Height)))
                : new Point(area.Left+(area.Width-Width)/2,area.Top+(area.Height-Height)/2);
            if(activeTab.HasValue) Sections.SelectedIndex=activeTab.Value;
        }
        void SaveGeneralSettings() {
            if(!Profiles.DataLoaded) return;
            var monitors=new List<MonitorAlias>();
            foreach(DataGridViewRow row in Profiles.Monitors.Rows) {
                var monitor=(MonitorAlias)row.Tag;
                monitors.Add(new MonitorAlias {Key=monitor.Key,ModelName=monitor.ModelName,Alias=Convert.ToString(row.Cells["Alias"].Value)});
            }
            Request("SaveGeneral",new GeneralSettingsEdit {ExitPolicy=Profiles.ExitPolicy.ValueIndex,Monitors=monitors.ToArray()});
        }
        void BindProfileButton(ToolStripMenuItem button,string action,ListView list) {
            button.Click+=delegate { Request(action,list.SelectedItems.Count==0 ? "" : (string)list.SelectedItems[0].Tag); };
        }
        public void AppliedBrightness(MonitorBrightness edit) {
            if(Brightness==null || Brightness.EditId!=edit.EditId) return;
            Brightness.LevelEdited=false;
            SaveStatus.Confirm(edit.EditId,String.IsNullOrEmpty(Brightness.PreferenceKey)?"Applied":"Saved");
        }
        public void RejectedBrightness(MonitorBrightness edit) {
            if(Brightness!=null && Brightness.EditId==edit.EditId) SaveStatus.EndDispatch(edit.EditId);
        }
        void Request(string command,object value) { if(Command!=null) Command(command,value); }
        void RequestHdrChange(string command) {
            enableHdr.Enabled=disableHdr.Enabled=false;
            Request(command,selectedId);
        }

        internal void SetAutomaticSwitching(bool enabled) {
            AutomaticOffNotice.Visible=!enabled;
            EnableAutomatic.Enabled=true;
        }
        public void SetDisplays(MonitorBrightness[] current) {
            displays=current;
            updatingPicker=true;
            try {
                if(selectedId==null && displays.Length>0) selectedId=displays[0].DisplayId;
                var names=Array.ConvertAll(displays,d=>d.Name);
                bool changed=DisplayPicker.Items.Count!=names.Length;
                for(int i=0;!changed && i<names.Length;i++) changed=!Equals(DisplayPicker.Items[i],names[i]);
                if(changed) {
                    if(DisplayPicker.DroppedDown) DisplayPicker.DroppedDown=false;
                    DisplayPicker.Items.Clear(); DisplayPicker.Items.AddRange(names);
                    DisplayPicker.FitItems();
                }
            } finally { updatingPicker=false; }
            RefreshBrightness();
        }
        void RefreshBrightness() {
            int index=Array.FindIndex(displays,item=>item.DisplayId==selectedId);
            updatingPicker=true;
            try { DisplayPicker.SelectedIndex=index; DisplayPicker.Enabled=displays.Length>0; }
            finally { updatingPicker=false; }
            var d=index<0 ? null : displays[index];
            bool hdrOff=d!=null && d.HdrOff;
            bool hdrOn=d!=null && !d.HdrOff;
            string profile=hdrOn ? d.HdrColorProfile ?? "" : "";
            hdrProfileCaption.Visible=profile.Length>0;
            if(hdrProfileTip.GetToolTip(hdrProfileLink)!=profile) hdrProfileTip.SetToolTip(hdrProfileLink,profile);
            hdrProfileLink.Visible=hdrOn;
            hdrStatus.Visible=hdrOff;
            enableHdr.Visible=hdrOff;
            disableHdr.Visible=hdrOn;
            enableHdr.Enabled=hdrOff && !d.Busy;
            disableHdr.Enabled=hdrOn && !d.Busy;
            if(hdrOn) {
                hdrProfileLink.Text=profile.Length>0 ? profile : "No HDR profile selected";
                hdrProfileLink.Bounds=profile.Length>0
                    ? new Rectangle(hdrStatus.Left,hdrProfileCaption.Bottom,hdrStatus.Width,hdrProfileLink.PreferredHeight)
                    : hdrStatus.Bounds;
                hdrProfileLink.AccessibleDescription="Open Windows color profile settings for "+d.Name+".";
            }
            if(Brightness!=null && (d==null || Brightness.DisplayId!=d.DisplayId || Brightness.PreferenceKey!=d.PreferenceKey)) {
                Brightness.CommitEdits();
                if(Sections.SelectedIndex==0) SaveStatus.ClearFeedback();
                Brightness.Dispose(); Brightness=null;
            }
            empty.Visible=d==null;
            if(d==null) {
                empty.Text=displays.Length==0 ? "Connect an HDR-capable display to adjust SDR brightness." : "This display is disconnected. Choose another display above.";
                UpdateResizeLimit();
                return;
            }
            if(Brightness==null) {
                var editor=new SdrBrightnessForm(d.Name,d.DisplayId,d.PreferenceKey,d.Level,d.Restore);
                editor.LoadSettings(d.DayLevel,d.NightLevel,d.Mode,d.DayStart,d.NightStart,d.Enforce);
                editor.EditStarted+=delegate { if(Sections.SelectedIndex==0) SaveStatus.ClearFeedback(); };
                editor.SettingsEdited+=delegate {
                    var edit=MonitorBrightness.Capture(editor);
                    if(Sections.SelectedIndex==0) SaveStatus.BeginEdit(edit.EditId,true);
                    Request("SaveBrightness",edit);
                };
                editor.Calibrate.Click+=delegate { Request("Calibrate",null); };
                editor.HdrSettings.Click+=delegate { Request("HdrSettings",null); };
                editor.NightLightSettings.Click+=delegate { Request("NightLight",null); };
                editor.LocationSettings.Click+=delegate { Request("Location",null); };
                Brightness=editor;
                editor.UseSettingsLayout();
                editor.Embed(brightnessBody);
                editor.SettingsColumns.SizeChanged+=delegate { UpdateResizeLimit(); };
                UpdateResizeLimit();
            }
            d.Refresh(Brightness);
            UpdateResizeLimit();
        }
    }

    // The tray owns actions and data; this window owns only its controls. Queue
    // immutable snapshots and button requests rather than crossing UI threads.
    public sealed class SettingsWindow : IDisposable, IWin32Window {
        public sealed class ActionButton {
            public volatile bool Enabled=true;
            public volatile string Text="";
            public event EventHandler Click;
            internal void Raise() { if(Click!=null) Click(this,EventArgs.Empty); }
        }
        sealed class Row {
            public readonly string Section,Executable,Status,Detected;
            public readonly bool Enabled,CanRemove;
            public Row(string section,string executable,string status,string detected,bool enabled,bool canRemove) { Section=section; Executable=executable; Status=status; Detected=detected; Enabled=enabled; CanRemove=canRemove; }
            public void AddTo(GameListsForm form) { form.AddRow(Section,Executable,Status,Detected,Enabled,CanRemove); }
        }
        sealed class Request {
            public int Action;
            public string Executable;
            public string[] Games;
            public bool? Enabled;
            public string Command;
            public object Data;
            public Action ConfirmSave,EndSaveDispatch;
        }
        public readonly ActionButton RefreshButton=new ActionButton(),UpdateCommunityButton=new ActionButton(),
            AddGameButton=new ActionButton(),EditRuleButton=new ActionButton(),LaunchButton=new ActionButton(),ShortcutButton=new ActionButton(),RemoveButton=new ActionButton();
        readonly ActionButton addRunningButton=new ActionButton();
        public event Action<string> RunningGameSelected;
        public event Action<string[],bool> EnableRequested;
        public event Action<string,object> CommandRequested;
        // The tray calls this only after persistence succeeds. A delayed operation can
        // retain its own callback across dispatches, including closing/reopening settings.
        public Action SaveConfirmation { get; private set; }
        readonly System.Collections.Concurrent.ConcurrentQueue<Action<SettingsForm>> updates=new System.Collections.Concurrent.ConcurrentQueue<Action<SettingsForm>>();
        IntPtr handle;
        public IntPtr Handle { get { return handle; } }
        volatile string activeBrightnessId;
        public string ActiveBrightnessId { get { return IsDisposed ? null : activeBrightnessId; } }

        public void SetStartup(bool enabled) {
            updates.Enqueue(window=>{
                window.StartWithWindows.Checked=enabled;
                window.StartWithWindows.Enabled=true;
            });
        }
        public void SetAutomaticSwitching(bool enabled) { updates.Enqueue(window=>window.SetAutomaticSwitching(enabled)); }
        public void SetCommunityApps(bool enabled) {
            updates.Enqueue(window=>{
                window.Games.UseCommunityApps.Checked=enabled;
                window.Games.UseCommunityApps.Enabled=true;
            });
        }
        public void SetDisplays(MonitorBrightness[] displays) { updates.Enqueue(window=>window.SetDisplays(displays)); }
        public void AppliedBrightness(MonitorBrightness edit) {
            updates.Enqueue(window=>window.AppliedBrightness(edit));
        }
        public void RejectedBrightness(MonitorBrightness edit) {
            updates.Enqueue(window=>window.RejectedBrightness(edit));
        }
        public void SetGeneral(int exitPolicy,MonitorAlias[] monitors) {
            updates.Enqueue(window=>{
                var profile=window.Profiles;
                if(profile.DataLoaded) return; // A second tab visit can queue a duplicate initial load.
                profile.ExitPolicy.SelectedIndex=exitPolicy;
                profile.Monitors.Rows.Clear();
                foreach(var m in monitors) profile.AddMonitor(m);
                profile.SetDataLoaded(true);
            });
        }
        public void SetProfileLists(DisplayChoice[] presets,DisplayChoice[] shortcuts) {
            updates.Enqueue(window=>window.Profiles.SetProfileLists(presets,shortcuts));
        }
        public void DiagnosticsCopied(bool copied) { updates.Enqueue(window=>window.Profiles.SetDiagnosticsCopied(copied)); }
        readonly ActionButton[] actions;
        readonly Func<SettingsForm> createForm;
        readonly System.Windows.Forms.Timer dispatchTimer=new System.Windows.Forms.Timer();
        readonly System.Collections.Concurrent.ConcurrentQueue<Request> requests=new System.Collections.Concurrent.ConcurrentQueue<Request>();
        readonly System.Collections.Generic.List<Row> pendingRows=new System.Collections.Generic.List<Row>();
        static readonly Row[] emptyRows=new Row[0];
        volatile Row[] snapshot=emptyRows;
        volatile string selectedExecutable="";
        string requestExecutable;
        volatile bool disposed,finished;
        bool dispatching;
        int busy,activate,pendingToggles;
        Thread uiThread;
        public Exception Error { get; private set; }
        public event EventHandler Failed;
        public bool IsDisposed { get { return disposed || finished; } }
        public string SelectedExecutable { get { return requestExecutable ?? selectedExecutable; } }
        public SettingsWindow(string settingsKey) : this(delegate {return new SettingsForm(settingsKey);}) { }
        internal SettingsWindow(Func<SettingsForm> createForm) {
            this.createForm=createForm;
            actions=new ActionButton[]{RefreshButton,UpdateCommunityButton,addRunningButton,AddGameButton,EditRuleButton,LaunchButton,ShortcutButton,RemoveButton};
            dispatchTimer.Interval=50;
            dispatchTimer.Tick+=delegate {
                if(disposed || dispatching) return;
                if(finished && requests.IsEmpty) {
                    Dispose();
                    if(Error!=null && Failed!=null) Failed(this,EventArgs.Empty);
                    return;
                }
                Request request;
                if(!requests.TryDequeue(out request)) return;
                dispatching=true; requestExecutable=request.Executable;
                SaveConfirmation=request.ConfirmSave;
                try {
                    if(request.Enabled.HasValue) {if(EnableRequested!=null) EnableRequested(request.Games,request.Enabled.Value);}
                    else if(request.Command!=null) { if(CommandRequested!=null) CommandRequested(request.Command,request.Data); }
                    else if(actions[request.Action]==addRunningButton) { if(RunningGameSelected!=null) RunningGameSelected((string)request.Data); }
                    else actions[request.Action].Raise();
                }
                finally {
                    if(request.EndSaveDispatch!=null) request.EndSaveDispatch();
                    SaveConfirmation=null; requestExecutable=null; dispatching=false;
                    if(request.Enabled.HasValue) Interlocked.Decrement(ref pendingToggles);
                    else if(request.Command==null) Interlocked.Exchange(ref busy,0);
                }
            };
        }
        public void ClearRows() { pendingRows.Clear(); }
        public void AddRow(string section,string executable,string status,string detected,bool enabled=true,bool canRemove=true) { pendingRows.Add(new Row(section,executable,status,detected,enabled,canRemove)); }
        public void FinishRows() { snapshot=pendingRows.ToArray(); }
        public void Show() {
            if(IsDisposed) return;
            if(uiThread==null) {
                uiThread=new Thread(Run); uiThread.IsBackground=true; uiThread.Name="HDR settings";
                uiThread.SetApartmentState(ApartmentState.STA); uiThread.Start(); dispatchTimer.Start();
            }
            Activate();
        }
        public void Activate() { Interlocked.Exchange(ref activate,1); }
        void TrackSave(Request request,SaveOverlay status,bool immediate) {
            var edit=Guid.NewGuid();
            status.BeginEdit(edit,immediate);
            request.ConfirmSave=delegate { if(!IsDisposed) updates.Enqueue(window=>window.SaveStatus.Confirm(edit)); };
            if(immediate) request.EndSaveDispatch=delegate { if(!IsDisposed) updates.Enqueue(window=>window.SaveStatus.EndDispatch(edit)); };
        }
        void ApplyUpdates(SettingsForm window) {
            Action<SettingsForm> update;
            while(updates.TryDequeue(out update)) update(window);
        }
        void Run() {
            try {
                using(var window=createForm()) using(var timer=new System.Windows.Forms.Timer {Interval=30}) {
                    var form=window.Games;
                    RunningGamePicker picker=null;
                    Action<string> prompt=message=>requests.Enqueue(new Request {Command="RunningGamePrompt",Data=message});
                    window.Command+=delegate(string command,object data) {
                        var request=new Request {Command=command,Data=data};
                        switch(command) {
                            case "SetCommunityApps": case "SaveGeneral": TrackSave(request,window.SaveStatus,true); break;
                            case "NewPreset": case "EditPreset": case "DeletePreset":
                            case "NewShortcut": case "EditShortcut": case "DeleteShortcut":
                                TrackSave(request,window.SaveStatus,false); break;
                        }
                        requests.Enqueue(request);
                    };
                    var buttons=new Button[]{form.RefreshButton,form.UpdateCommunityButton,form.AddRunningButton,form.AddGameButton};
                    var menuItems=new ToolStripMenuItem[]{form.EditRuleButton,form.LaunchButton,form.ShortcutButton,form.RemoveButton};
                    form.EnableRequested+=delegate(string[] games,bool enabled) {
                        Interlocked.Increment(ref pendingToggles);
                        var request=new Request {Games=games,Enabled=enabled};
                        TrackSave(request,window.SaveStatus,true);
                        requests.Enqueue(request);
                    };
                    for(int i=0;i<actions.Length;i++) {
                        int index=i;
                        EventHandler click=delegate {
                            if(Interlocked.CompareExchange(ref busy,1,0)!=0) return;
                            form.AllowToggle=false;
                            var request=new Request {Action=index,Executable=form.SelectedExecutable};
                            if(actions[index]==addRunningButton) {
                                picker=new RunningGamePicker(window,retry=>prompt(retry ? "No executable found." : "Add running game"),path=>{
                                    picker=null;
                                    prompt(null);
                                    if(path==null) {
                                        Interlocked.Exchange(ref busy,0);
                                        return;
                                    }
                                    request.Data=path;
                                    TrackSave(request,window.SaveStatus,false);
                                    requests.Enqueue(request);
                                });
                                try { picker.Start(); }
                                catch(Exception error) {
                                    picker.Dispose();
                                    picker=null;
                                    Interlocked.Exchange(ref busy,0);
                                    using(var message=new DialogMessageForm(error.Message,MessageBoxButtons.OK)) message.ShowDialog(window);
                                }
                                return;
                            }
                            if(actions[index]==UpdateCommunityButton) {
                                window.SaveStatus.ClearFeedback();
                                form.CommunityUpdateStatus.ClearFeedback();
                                request.ConfirmSave=delegate {
                                    if(!IsDisposed) updates.Enqueue(w=>w.Games.CommunityUpdateStatus.ShowConfirmation("\u2713 Community list updated"));
                                };
                            } else if(actions[index]!=RefreshButton)
                                TrackSave(request,window.SaveStatus,false);
                            requests.Enqueue(request);
                        };
                        if(i<buttons.Length) buttons[i].Click+=click;
                        else menuItems[i-buttons.Length].Click+=click;
                    }
                    Row[] displayed=emptyRows;
                    Action apply=delegate {
                        if(disposed) {window.Close();return;}
                        if(picker!=null) return;
                        ApplyUpdates(window);
                        activeBrightnessId=window.ActiveBrightnessId;
                        bool saving=Volatile.Read(ref pendingToggles)>0;
                        Row[] current=snapshot;
                        if(!saving && !Object.ReferenceEquals(displayed,current)) {
                            form.ClearRows();
                            foreach(var row in current) row.AddTo(form);
                            form.FinishRows(); displayed=current;
                        }
                        selectedExecutable=form.SelectedExecutable;
                        form.AllowToggle=Volatile.Read(ref busy)==0;
                        for(int i=0;i<actions.Length;i++) {
                            bool enabled=actions[i].Enabled && form.AllowToggle;
                            string text=actions[i].Text;
                            if(i<buttons.Length) {
                                if(buttons[i].Enabled!=enabled) buttons[i].Enabled=enabled;
                                if(text.Length>0 && buttons[i].Text!=text) buttons[i].Text=text;
                            } else {
                                var item=menuItems[i-buttons.Length];
                                enabled=enabled && selectedExecutable.Length>0 && (item!=form.RemoveButton || form.CanRemoveSelected);
                                if(item.Enabled!=enabled) item.Enabled=enabled;
                                if(text.Length>0 && item.Text!=text) item.Text=text;
                            }
                        }
                        if(Interlocked.Exchange(ref activate,0)!=0) {
                            if(window.WindowState==FormWindowState.Minimized) window.WindowState=FormWindowState.Normal;
                            window.Activate();
                        }
                    };
                    timer.Tick+=delegate {apply();};
                    window.Shown+=delegate {
                        handle=window.Handle;
                        apply(); timer.Start();
                        if(Object.ReferenceEquals(snapshot,emptyRows)) requests.Enqueue(new Request {Command="LoadGames"});
                    };
                    if(disposed) return;
                    // Build the initial brightness controls before Windows shows the form.
                    ApplyUpdates(window);
                    try { Application.Run(window); }
                    finally {
                        if(picker!=null) { picker.Dispose(); prompt(null); }
                    }
                }
            } catch(Exception error) {Error=error;}
            finally {handle=IntPtr.Zero; finished=true;}
        }
        public void Dispose() {
            if(disposed) return;
            disposed=true; dispatchTimer.Dispose();
            // The window's own timer closes it, without waiting on the tray UI.
        }
    }
}
