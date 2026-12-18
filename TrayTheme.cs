using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace LocalHdrMenu {
    public static class TrayUpdateBadge {
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
        public static Icon Create(Icon source) {
            using(var bitmap=new Bitmap(source.Width,source.Height)) {
                using(var graphics=Graphics.FromImage(bitmap)) {
                    graphics.DrawIcon(source,new Rectangle(0,0,bitmap.Width,bitmap.Height));
                    graphics.SmoothingMode=SmoothingMode.AntiAlias;
                    float scale=bitmap.Width/16f;
                    var badge=new RectangleF(bitmap.Width-7.5f*scale,0.5f*scale,7f*scale,7f*scale);
                    using(var fill=new SolidBrush(Color.FromArgb(255,98,98)))
                    using(var outline=new Pen(Color.FromArgb(35,35,35),scale)) {
                        graphics.FillEllipse(fill,badge);
                        graphics.DrawEllipse(outline,badge);
                    }
                }
                IntPtr handle=bitmap.GetHicon();
                try { using(var borrowed=Icon.FromHandle(handle)) return (Icon)borrowed.Clone(); }
                finally { DestroyIcon(handle); }
            }
        }
    }

    public class DialogForm : Form {
        // Shared for the helper's lifetime across its window threads.
        public static Icon ApplicationIcon { get; set; }
        readonly Icon windowIcon;
        public DialogForm() {
            DoubleBuffered=true;
            if(ApplicationIcon!=null) {
                windowIcon=(Icon)ApplicationIcon.Clone();
                Icon=windowIcon;
            }
        }
        protected override void Dispose(bool disposing) {
            base.Dispose(disposing);
            if(disposing && windowIcon!=null) windowIcon.Dispose();
        }
        [DllImport("user32.dll")] internal static extern int GetWindowLong(IntPtr window,int index);
        [DllImport("user32.dll")] internal static extern int SetWindowLong(IntPtr window,int index,int value);
        internal void PaintTabChange(Action change) {
            const int extendedStyle=-20, composited=0x02000000;
            var window=Handle;
            bool wasComposited=(GetWindowLong(window,extendedStyle)&composited)!=0;
            try {
                if(!wasComposited) SetWindowLong(window,extendedStyle,GetWindowLong(window,extendedStyle)|composited);
                change();
                if(IsHandleCreated && Handle==window)
                    RedrawWindow(window,IntPtr.Zero,IntPtr.Zero,0x0185); // INVALIDATE | ERASE | ALLCHILDREN | UPDATENOW
            } finally {
                if(!wasComposited && IsHandleCreated && Handle==window)
                    SetWindowLong(window,extendedStyle,GetWindowLong(window,extendedStyle)&~composited);
            }
        }
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int size);
        [DllImport("dwmapi.dll")] protected static extern int DwmFlush();
        internal static bool DisableWindowTransitions(IntPtr window) {
            int disabled=1;
            return DwmSetWindowAttribute(window,3 /* DWMWA_TRANSITIONS_FORCEDISABLED */,ref disabled,sizeof(int))==0;
        }
        [DllImport("user32.dll")] internal static extern bool RedrawWindow(IntPtr window,IntPtr rect,IntPtr region,uint flags);
        bool cloaked;
        protected bool IsCloaked { get { return cloaked; } }
        protected void Cloak(bool value) {
            if(!TopLevel || !IsHandleCreated) return;
            int enabled=value?1:0;
            if(DwmSetWindowAttribute(Handle,13 /* DWMWA_CLOAK */,ref enabled,4)>=0) cloaked=value;
        }
        internal void Embed(Panel page) {
            TopLevel=false;
            FormBorderStyle=FormBorderStyle.None;
            MinimumSize=Size.Empty;
            Dock=DockStyle.Fill;
            page.Controls.Add(this);
            Show();
        }
        internal void CloseSettings() { ((Form)TopLevelControl).Close(); }
        internal const int SettingsMargin=12, SettingsFooterHeight=2*SettingsMargin+38;
        internal Panel CreateSettingsFooter() {
            var footer=new Panel {Width=ClientSize.Width,Height=SettingsFooterHeight,Dock=DockStyle.Bottom};
            var close=new DialogButton(ButtonIcon.Close) {Text="Close",Bounds=new Rectangle(footer.Width-100,SettingsMargin,100,38),
                Anchor=AnchorStyles.Top|AnchorStyles.Right};
            close.Click+=delegate { CloseSettings(); };
            footer.Controls.Add(close); Controls.Add(footer); CancelButton=close;
            return footer;
        }
        internal static SaveStatusLabel AddFooterAction(Panel footer,Button button,string statusName) {
            button.SetBounds(0,SettingsMargin,220,38);
            var status=new SaveStatusLabel {Name=statusName,Tag="muted"};
            status.SetBounds(button.Right+16,button.Top,200,button.Height);
            footer.Controls.AddRange(new Control[]{button,status});
            return status;
        }
        protected override void OnHandleCreated(EventArgs e) {
            // Hide the frame as well as the body before Windows can display either.
            Cloak(true);
            base.OnHandleCreated(e);
            if(Visible) BeginInvoke(new MethodInvoker(Reveal));
        }
        protected override void OnHandleDestroyed(EventArgs e) {
            cloaked=false;
            base.OnHandleDestroyed(e);
        }
        protected override void SetVisibleCore(bool value) {
            bool opening=value && !Visible;
            if(opening) Cloak(true);
            base.SetVisibleCore(value);
            // Queue behind WinForms' Shown callbacks, including modal dialogs and
            // subsequent shows. No fixed delay or nested message loop is needed.
            if(opening && IsHandleCreated && Visible) BeginInvoke(new MethodInvoker(Reveal));
        }
        void Reveal() {
            if(IsDisposed || !IsHandleCreated || !Visible || (!cloaked && Opacity!=0)) return;
            try {
                PerformLayout();
                // Paint the frame and all child HWNDs into the hidden DWM surface.
                // INVALIDATE | ERASE | ALLCHILDREN | UPDATENOW | FRAME
                RedrawWindow(Handle,IntPtr.Zero,IntPtr.Zero,0x0585);
            } finally {
                if(!IsDisposed && IsHandleCreated) {
                    if(Opacity==0) {
                        Opacity=1;
                        DwmFlush(); // Let the opaque surface catch up with the title bar before uncloaking.
                    }
                    Cloak(false);
                }
            }
        }
        // Native lists manage their own paint buffers. Compositing the entire
        // HWND tree delays presenting those buffers during scrolling/selection.
        // The initial reveal above already prevents partially painted openings.
    }
    // Shared dialog styling stays here so the standalone brightness panel can use it too.
    public class DialogTextInput : UserControl {
        public readonly TextBox Editor=new TextBox();
        public DialogTextInput() {
            DoubleBuffered=true; TabStop=false; Size=new Size(200,36);
            Editor.BorderStyle=BorderStyle.None;
            Controls.Add(Editor);
            Editor.Enter+=delegate { Invalidate(); }; Editor.Leave+=delegate { Invalidate(); };
            Editor.TextChanged+=delegate { OnTextChanged(EventArgs.Empty); };
            EnabledChanged+=delegate { ApplyTheme(); Invalidate(); };
        }
        public override string Text { get { return Editor==null?"":Editor.Text; } set { if(Editor!=null) Editor.Text=value; } }
        protected virtual int ReservedWidth { get { return 0; } }
        protected override void OnLayout(LayoutEventArgs e) {
            base.OnLayout(e);
            if(Editor==null) return;
            int pad=Math.Max(8,(int)(10*Font.Size/10));
            Editor.SetBounds(pad,Math.Max(2,(Height-Editor.PreferredHeight)/2),Math.Max(10,Width-2*pad-ReservedWidth),Editor.PreferredHeight);
            Editor.AccessibleName=AccessibleName;
        }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            if(SystemInformation.HighContrast) { ControlPaint.DrawBorder(e.Graphics,ClientRectangle,SystemColors.WindowText,ButtonBorderStyle.Solid); return; }
            e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using(var path=DialogTheme.ControlOutline(ClientSize,Font))
            using(var fill=new SolidBrush(DialogTheme.Surface))
            using(var pen=new Pen(ContainsFocus?DialogTheme.Accent:DialogTheme.Border)) { e.Graphics.FillPath(fill,path); e.Graphics.DrawPath(pen,path); }
        }
        public void ApplyTheme() {
            if(SystemInformation.HighContrast) return;
            BackColor=DialogTheme.Surface; Editor.BackColor=DialogTheme.Surface; Editor.ForeColor=Enabled?DialogTheme.Text:DialogTheme.Muted; Editor.BorderStyle=BorderStyle.None;
        }
        protected override void OnPaintBackground(PaintEventArgs e) {
            if(SystemInformation.HighContrast) base.OnPaintBackground(e);
            else e.Graphics.Clear(Parent==null?DialogTheme.Background:Parent.BackColor);
        }
    }
    public sealed class DialogNumberInput : DialogTextInput {
        readonly DialogButton decrease=new DialogButton(),increase=new DialogButton();
        int current,minimum,maximum=300;
        public int Minimum { get { return minimum; } set { minimum=value; Value=current; } }
        public int Maximum { get { return maximum; } set { maximum=value; Value=current; } }
        public int Value { get { Commit(); return current; } set { current=Math.Max(minimum,Math.Min(maximum,value)); Editor.Text=current.ToString(); } }
        protected override int ReservedWidth { get { return (int)(64*Font.Size/10); } }
        public DialogNumberInput() {
            Editor.Text="0"; Editor.TextAlign=HorizontalAlignment.Center;
            decrease.Text="\u2212"; increase.Text="+"; decrease.StepGlyph=-1; increase.StepGlyph=1;
            decrease.AccessibleName="Decrease delay"; increase.AccessibleName="Increase delay";
            Controls.AddRange(new Control[]{decrease,increase});
            decrease.Click+=delegate { Step(-1); }; increase.Click+=delegate { Step(1); };
            Editor.Leave+=delegate { Commit(); };
            Editor.KeyDown+=delegate(object sender,KeyEventArgs e) {
                if(e.KeyCode==Keys.Up || e.KeyCode==Keys.Down) { Step(e.KeyCode==Keys.Up?1:-1); e.SuppressKeyPress=true; }
            };
        }
        void Commit() { int parsed; Value=Int32.TryParse(Editor.Text,out parsed)?parsed:current; }
        public void Step(int amount) { Value=Value+amount; Editor.Focus(); Editor.SelectAll(); }
        protected override void OnLayout(LayoutEventArgs e) {
            base.OnLayout(e); if(decrease==null || increase==null) return;
            int side=ReservedWidth/2,pad=Math.Max(2,(int)Math.Round(4*Font.Size/10f));
            decrease.SetBounds(Width-2*side-pad,pad,side,Height-2*pad);
            increase.SetBounds(Width-side-pad,pad,side,Height-2*pad);
        }
    }
    public static class DialogTheme {
        public static readonly Color Background=Color.FromArgb(24,26,29), Surface=Color.FromArgb(34,37,41),
            Text=Color.FromArgb(237,240,243), Muted=Color.FromArgb(160,168,178), Accent=Color.FromArgb(137,214,190),
            Border=Color.FromArgb(59,64,71), Selection=Color.FromArgb(49,76,70);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int size);
        [DllImport("uxtheme.dll",CharSet=CharSet.Unicode)] static extern int SetWindowTheme(IntPtr window,string application,string classes);
        public static GraphicsPath Round(RectangleF rect,float radius) {
            var path=new GraphicsPath(); float d=radius*2;
            path.AddArc(rect.X,rect.Y,d,d,180,90); path.AddArc(rect.Right-d,rect.Y,d,d,270,90);
            path.AddArc(rect.Right-d,rect.Bottom-d,d,d,0,90); path.AddArc(rect.X,rect.Bottom-d,d,d,90,90); path.CloseFigure(); return path;
        }
        internal static GraphicsPath ControlOutline(Size size,Font font) {
            var bounds=new RectangleF(.5f,.5f,Math.Max(1,size.Width-1),Math.Max(1,size.Height-1));
            return Round(bounds,Math.Min(7*font.Size/10f,Math.Min(bounds.Width,bounds.Height)/2));
        }
        public static Label Heading(string text,int x,int y,int width) {
            return new Label {Text=text,Bounds=new Rectangle(x,y,width,38),Font=new Font("Segoe UI Semibold",21),AutoEllipsis=true};
        }
        public static Label Caption(string text,int x,int y,int width,int height) {
            return new Label {Text=text,Bounds=new Rectangle(x,y,width,height),Tag="muted"};
        }
        public static Label AddSettingsHeader(Control page,string title,string description) {
            var caption=Caption(description,0,45,page.ClientSize.Width,28);
            caption.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
            page.Controls.Add(Heading(title,0,0,400));
            page.Controls.Add(caption);
            return caption;
        }
        internal static Pen MarkPen(Color color,float scale) {
            return new Pen(color,2*scale) {StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round};
        }
        internal static CheckState ColumnCheckState(int enabled,int total) {
            return enabled==0 ? CheckState.Unchecked : enabled==total ? CheckState.Checked : CheckState.Indeterminate;
        }
        internal static string CheckMark(CheckState state) {
            return state==CheckState.Checked?"\u2611":state==CheckState.Indeterminate?"\u229f":"\u2610";
        }
        internal static int ColumnInset(int fontHeight) { return Math.Max(10,(int)Math.Round(10*fontHeight/18f)); }
        internal const TextFormatFlags ColumnText=TextFormatFlags.NoPadding|TextFormatFlags.VerticalCenter|
            TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine;
        public static void DrawCheck(Graphics g,RectangleF bounds,CheckState state,bool enabled,bool highlighted,bool focused) {
            var saved=g.Save(); g.SmoothingMode=SmoothingMode.AntiAlias;
            float scale=bounds.Width/18f;
            if(focused) using(var path=Round(RectangleF.Inflate(bounds,3*scale,3*scale),6*scale)) using(var pen=new Pen(Accent,Math.Max(1,scale))) g.DrawPath(pen,path);
            bool marked=state!=CheckState.Unchecked;
            Color fill=marked?(enabled?Accent:Border):Surface;
            Color edge=enabled && highlighted?Accent:enabled?Muted:Border;
            using(var path=Round(bounds,4*scale)) using(var brush=new SolidBrush(fill)) using(var pen=new Pen(marked?fill:edge,Math.Max(1,scale))) {
                g.FillPath(brush,path); g.DrawPath(pen,path);
            }
            if(marked) using(var pen=MarkPen(enabled?Background:Muted,scale)) {
                float x=bounds.Left,y=bounds.Top;
                if(state==CheckState.Indeterminate) g.DrawLine(pen,x+5*scale,y+9*scale,x+13*scale,y+9*scale);
                else g.DrawLines(pen,new PointF[]{new PointF(x+4*scale,y+9*scale),new PointF(x+7.5f*scale,y+12.5f*scale),new PointF(x+14*scale,y+5.5f*scale)});
            }
            g.Restore(saved);
        }
        internal static bool EraseListBackground(ListBox list,ref Message m) {
            // A native focus change can erase rows even on an opaque list.
            if(m.Msg!=0x14 || m.WParam==IntPtr.Zero || list.Items.Count==0) return false; // WM_ERASEBKGND
            int bottom=list.GetItemRectangle(list.Items.Count-1).Bottom;
            if(bottom<list.ClientSize.Height) using(var g=Graphics.FromHdc(m.WParam))
            using(var brush=new SolidBrush(list.BackColor))
                g.FillRectangle(brush,0,bottom,list.ClientSize.Width,list.ClientSize.Height-bottom);
            m.Result=(IntPtr)1;
            return true;
        }
        internal static void DrawBufferedRow(DrawItemEventArgs e,Action<DrawItemEventArgs> draw) {
            if(e.Bounds.Width<=0 || e.Bounds.Height<=0) return;
            using(var row=BufferedGraphicsManager.Current.Allocate(e.Graphics,e.Bounds)) {
                // GDI text and GDI+ shapes both draw relative to the row's origin.
                row.Graphics.ResetTransform();
                var bounds=new Rectangle(Point.Empty,e.Bounds.Size);
                draw(new DrawItemEventArgs(row.Graphics,e.Font,bounds,e.Index,e.State,e.ForeColor,e.BackColor));
                row.Render();
            }
        }
        public static void Apply(Control control) {
            if(SystemInformation.HighContrast) return;
            control.BackColor=Background; control.ForeColor=Text;
            if(control is ListView || control is ListBox || control is ScrollBar || (control is ScrollableControl && ((ScrollableControl)control).AutoScroll)) {
                control.HandleCreated+=delegate { SetWindowTheme(control.Handle,"DarkMode_Explorer",null); };
                if(control.IsHandleCreated) SetWindowTheme(control.Handle,"DarkMode_Explorer",null);
            }
            if((string)(control.Tag as string)=="muted") control.ForeColor=Muted;
            var form=control as Form;
            if(form!=null) form.HandleCreated+=delegate {
                try { int dark=1,round=2; DwmSetWindowAttribute(form.Handle,20,ref dark,4); DwmSetWindowAttribute(form.Handle,33,ref round,4); }
                catch(DllNotFoundException) { } catch(EntryPointNotFoundException) { }
            };
            var button=control as Button;
            if(button!=null) {
                button.FlatStyle=FlatStyle.Flat; button.FlatAppearance.BorderSize=0; button.BackColor=Surface;
                if(button.AccessibleRole!=AccessibleRole.PageTab) button.Cursor=Cursors.Hand;
            }
            if(control is TextBox || control is ComboBox || control is NumericUpDown || control is CheckedListBox) control.BackColor=Surface;
            var text=control as TextBox; if(text!=null) text.BorderStyle=BorderStyle.FixedSingle;
            var combo=control as ComboBox; if(combo!=null && !(combo is DialogComboBox)) {
                combo.FlatStyle=FlatStyle.Flat; combo.DrawMode=DrawMode.OwnerDrawFixed; combo.ItemHeight=24;
                combo.DrawItem+=delegate(object sender,DrawItemEventArgs e) {
                    using(var brush=new SolidBrush((e.State&DrawItemState.Selected)!=0?Selection:Surface)) e.Graphics.FillRectangle(brush,e.Bounds);
                    string label=e.Index>=0?combo.GetItemText(combo.Items[e.Index]):combo.Text;
                    var bounds=e.Bounds; bounds.Inflate(-6,0);
                    TextRenderer.DrawText(e.Graphics,label,combo.Font,bounds,combo.Enabled?Text:Muted,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
                    if((e.State&DrawItemState.Focus)!=0) e.DrawFocusRectangle();
                };
            }
            var checks=control as CheckedListBox; if(checks!=null) { checks.BorderStyle=BorderStyle.None; checks.IntegralHeight=false; }
            var list=control as DialogListView;
            if(list!=null) {
                list.BorderStyle=BorderStyle.None; list.BackColor=Surface; list.OwnerDraw=true;
                // An image slot gives native rows comfortable, DPI-scaled vertical spacing.
                int rowHeight=list is GameListsForm.GameListView ? list.Font.Height+8 : 36;
                var spacing=new ImageList {ImageSize=new Size(1,rowHeight),ColorDepth=ColorDepth.Depth32Bit}; list.SmallImageList=spacing;
                list.Disposed+=delegate { spacing.Dispose(); };
                list.DrawColumnHeader+=delegate(object sender,DrawListViewColumnHeaderEventArgs e) {
                    var games=list as GameListsForm.GameListView;
                    if(games!=null) { games.DrawHeader(e); return; }
                    using(var brush=new SolidBrush(Surface)) e.Graphics.FillRectangle(brush,e.Bounds);
                    list.DrawColumnText(e.Graphics,e.Header.Text,e.Bounds,Muted);
                };
            }
            var grid=control as DataGridView;
            if(grid!=null) {
                grid.BackgroundColor=Surface; grid.BorderStyle=BorderStyle.None; grid.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;
                grid.GridColor=Border; grid.EnableHeadersVisualStyles=false; grid.ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None;
                grid.ColumnHeadersHeight=38; grid.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
                grid.RowTemplate.Height=38; grid.DefaultCellStyle.BackColor=Surface; grid.DefaultCellStyle.ForeColor=Text;
                grid.DefaultCellStyle.SelectionBackColor=Selection; grid.DefaultCellStyle.SelectionForeColor=Text;
                grid.ColumnHeadersDefaultCellStyle.BackColor=Surface; grid.ColumnHeadersDefaultCellStyle.ForeColor=Muted;
                grid.ColumnHeadersDefaultCellStyle.SelectionBackColor=Surface;
                Action sizeRows=delegate {
                    // The grid adds glyph overhang and two more pixels to header labels.
                    int pad=ColumnInset(grid.Font.Height)-(int)Math.Ceiling(grid.Font.Height/6.0)-1;
                    grid.DefaultCellStyle.Padding=new Padding(pad,4,pad,4);
                    grid.ColumnHeadersDefaultCellStyle.Padding=new Padding(pad-2,0,pad-2,0);
                    int height=(int)Math.Round(38*grid.Font.Size/10f);
                    grid.RowTemplate.Height=height; grid.ColumnHeadersHeight=height;
                    foreach(DataGridViewRow row in grid.Rows) row.Height=height;
                };
                grid.FontChanged+=delegate { sizeRows(); }; sizeRows();
            }
            foreach(Control child in control.Controls) Apply(child);
            var paddedInput=control as DialogTextInput;
            if(paddedInput!=null) paddedInput.ApplyTheme();
        }
    }
    internal sealed class SaveOverlay : Control {
        const int Delay=350, FadeIn=160, Hold=1400, FadeOut=200;
        readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer();
        readonly System.Diagnostics.Stopwatch elapsed=new System.Diagnostics.Stopwatch();
        Guid current;
        bool pending;
        long fadeOutAt;
        byte opacity;
        static bool Animate { get { return !SystemInformation.HighContrast && SystemInformation.IsMenuFadeEnabled; } }
        [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr hwnd,int key,byte opacity,int flags);
        protected override CreateParams CreateParams {
            get {
                var cp=base.CreateParams;
                // A layered, transparent child lets Windows hit-test the controls beneath it.
                cp.ExStyle|=0x80020; // WS_EX_LAYERED | WS_EX_TRANSPARENT
                return cp;
            }
        }
        internal SaveOverlay() {
            Name="SaveStatus"; AccessibleRole=AccessibleRole.StaticText;
            SetStyle(ControlStyles.Selectable,false);
            DoubleBuffered=true; TabStop=false; Visible=false;
            Size=new Size(148,134);
            timer.Tick+=delegate { if(pending && Text.Length==0) Display("Saving\u2026"); else UpdateOpacity(); };
        }
        void UpdateOpacity() {
            long now=elapsed.ElapsedMilliseconds;
            double amount=1;
            int interval=16;
            if(Animate && now<FadeIn) amount=(double)now/FadeIn;
            else if(pending) timer.Stop();
            else if(now<fadeOutAt) interval=(int)(fadeOutAt-now);
            else if(Animate && now<fadeOutAt+FadeOut) amount=1-(double)(now-fadeOutAt)/FadeOut;
            else { ClearFeedback(); return; }
            opacity=(byte)Math.Round(255*amount*amount*(3-2*amount));
            if(IsHandleCreated) SetLayeredWindowAttributes(Handle,0,opacity,2);
            timer.Interval=interval;
        }
        internal void BeginEdit(Guid edit,bool immediate) {
            ClearFeedback();
            current=edit;
            pending=immediate;
            if(pending) { timer.Interval=Delay; timer.Start(); }
        }
        internal void Confirm(Guid edit,string message="Saved") {
            if(edit!=current || edit==Guid.Empty) return;
            timer.Stop();
            pending=false;
            Display(message);
        }
        internal void EndDispatch(Guid edit) {
            // A deferred confirmation may still arrive for this edit.
            if(edit==current && pending) Dismiss();
        }
        internal void ClearFeedback() {
            current=Guid.Empty;
            Dismiss();
        }
        void Dismiss() {
            timer.Stop(); pending=false; Hide(); Text=AccessibleName="";
        }
        protected override void OnHandleCreated(EventArgs e) {
            base.OnHandleCreated(e);
            SetLayeredWindowAttributes(Handle,0,opacity,2);
        }
        void Display(string message) {
            // A slow save changes its icon in place, even midway through the fade-in.
            if(Text.Length==0) elapsed.Restart();
            fadeOutAt=Math.Max(Animate?FadeIn:0,elapsed.ElapsedMilliseconds)+Hold;
            Text=AccessibleName=message;
            CenterOnWindow();
            BringToFront();
            timer.Start();
            UpdateOpacity();
            Show();
            if(IsHandleCreated) {
                Invalidate();
                AccessibilityNotifyClients(AccessibleEvents.SystemAlert,-1);
            }
        }
        internal void CenterOnWindow() {
            Location=new Point((Parent.ClientSize.Width-Width)/2,(Parent.ClientSize.Height-Height)/2);
        }
        protected override void OnResize(EventArgs e) {
            base.OnResize(e);
            if(Width>0 && Height>0)
                using(var outline=DialogTheme.Round(ClientRectangle,Width*.117f))
                    Region=new Region(outline);
        }
        protected override void OnPaint(PaintEventArgs e) {
            var g=e.Graphics;
            bool contrast=SystemInformation.HighContrast;
            Color text=contrast?SystemColors.WindowText:DialogTheme.Text;
            Color mark=contrast?text:pending?DialogTheme.Muted:Color.FromArgb(130,235,202);
            float scale=Width/148f;
            g.Clear(contrast?SystemColors.Window:DialogTheme.Surface);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var outline=DialogTheme.Round(new RectangleF(.7f,.7f,Width-1.4f,Height-1.4f),17*scale))
            using(var border=new Pen(contrast?text:Color.FromArgb(92,97,104),Math.Max(1,scale)))
                g.DrawPath(border,outline);
            var state=g.Save();
            g.ScaleTransform(scale,scale);
            using(var pen=new Pen(mark,pending?3.2f:5f) {StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round}) {
                if(pending) {
                    g.DrawEllipse(pen,56,28,36,36);
                    g.DrawLines(pen,new[]{new Point(74,36),new Point(74,46),new Point(81,50)});
                } else g.DrawLines(pen,new[]{new Point(55,47),new Point(67,59),new Point(93,33)});
            }
            g.Restore(state);
            using(var font=new Font("Segoe UI Semibold",24*scale,FontStyle.Regular,GraphicsUnit.Pixel))
                TextRenderer.DrawText(g,Text,font,new Rectangle(0,(int)(74*scale),Width,(int)(34*scale)),text,
                    TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
        }
        protected override void Dispose(bool disposing) {
            if(disposing) timer.Dispose();
            base.Dispose(disposing);
        }
    }
    internal sealed class SaveStatusLabel : Label {
        readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer();
        string idleText="";

        internal SaveStatusLabel() {
            TextAlign=ContentAlignment.MiddleLeft;
            UseCompatibleTextRendering=false;
            timer.Tick+=delegate { ClearFeedback(); };
        }
        internal void SetIdleText(string message) {
            idleText=message;
            if(!timer.Enabled) Text=message;
        }
        internal void ShowConfirmation(string message,int milliseconds=2000) {
            timer.Stop();
            Text=message;
            timer.Interval=milliseconds;
            timer.Start();
        }
        internal void ClearFeedback() {
            timer.Stop();
            Text=idleText;
        }
        protected override void OnPaint(PaintEventArgs e) {
            if(!Text.StartsWith("\u2713 ",StringComparison.Ordinal)) { base.OnPaint(e); return; }
            int side=(int)Math.Round(Font.SizeInPoints*e.Graphics.DpiX/72f);
            var color=Enabled?ForeColor:SystemColors.GrayText;
            UiIcons.Draw(e.Graphics,ButtonIcon.Confirm,0,(Height-side)/2,side,
                SystemInformation.HighContrast || !Enabled?color:Color.Empty,BackColor);
            int left=side+2;
            var caption=new Rectangle(left,0,Math.Max(0,Width-left),Height);
            TextRenderer.DrawText(e.Graphics,Text.Substring(2),Font,caption,color,
                TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
        }
        protected override void Dispose(bool disposing) {
            if(disposing) timer.Dispose();
            base.Dispose(disposing);
        }
    }
    public class DialogListView : ListView {
        [DllImport("user32.dll")] static extern bool ShowScrollBar(IntPtr window,int bar,bool show);
        [DllImport("user32.dll")] protected static extern IntPtr SendMessage(IntPtr window,int message,IntPtr wparam,IntPtr lparam);
        Button add;
        ToolStripMenuItem edit,delete;
        readonly ToolTip tips=new ToolTip();
        ListViewItem pressedItem;
        ButtonIcon pressedIcon;
        Rectangle hot;
        public DialogListView() { DoubleBuffered=true; Disposed+=delegate { tips.Dispose(); }; }
        internal int Inset { get { return DialogTheme.ColumnInset(FontHeight); } }
        internal int CheckSize { get { return (int)Math.Round(16*FontHeight/18f); } }
        internal void DrawColumnCheck(Graphics graphics,Rectangle cell,CheckState value,bool enabled) {
            int side=Math.Min(CheckSize,cell.Height-4);
            // The divider is drawn two pixels before the native column boundary.
            var box=new Rectangle(cell.Left+(cell.Width-2-side)/2,cell.Top+(cell.Height-side)/2,side,side);
            if(SystemInformation.HighContrast) {
                var state=value==CheckState.Unchecked?ButtonState.Normal:ButtonState.Checked;
                if(!enabled) state|=ButtonState.Inactive;
                if(value==CheckState.Indeterminate) ControlPaint.DrawMixedCheckBox(graphics,box,state);
                else ControlPaint.DrawCheckBox(graphics,box,state);
            } else DialogTheme.DrawCheck(graphics,box,value,enabled,false,false);
        }
        internal void DrawColumnText(Graphics graphics,string text,Rectangle cell,Color color) {
            cell.Inflate(-Inset,0);
            if(cell.Width>0 && !String.IsNullOrEmpty(text)) TextRenderer.DrawText(graphics,text,Font,cell,color,DialogTheme.ColumnText);
        }
        internal int ActionWidth { get { return Math.Max(28,(int)Math.Round(FontHeight*1.7)); } }
        internal bool HasActions { get { return add!=null; } }
        internal bool CanAdd { get; private set; }
        internal int ActionCount { get { return (HasActions?2:0)+(VirtualMode?1:0); } }
        // Game lists center their buttons in the last column. Profile lists share the Name column.
        internal int ActionLeft {
            get {
                if(!VirtualMode) return ClientSize.Width-2*ActionWidth;
                int width=Columns[Columns.Count-1].Width;
                return ClientSize.Width-width+(width-ActionCount*ActionWidth)/2;
            }
        }
        internal void SetListActions(Button addButton,ToolStripMenuItem editItem,ToolStripMenuItem deleteItem,bool canAdd=true) {
            add=addButton; edit=editItem; delete=deleteItem;
            CanAdd=canAdd;
            add.EnabledChanged+=delegate { Invalidate(); };
            if(CanAdd) AccessibleDescription+=" Insert to add.";
            AccessibleDescription=(AccessibleDescription+" F2 to edit, Delete to remove.").TrimStart();
            if(SystemInformation.HighContrast) {
                OwnerDraw=true;
                if(!VirtualMode) DrawColumnHeader+=delegate(object sender,DrawListViewColumnHeaderEventArgs e) { e.DrawDefault=true; };
            }
            FitColumns();
        }
        void DrawIcon(Graphics g,ButtonIcon icon,Rectangle bounds,bool enabled,bool selected) {
            bool contrast=SystemInformation.HighContrast;
            Color ink=contrast ? (!enabled?SystemColors.GrayText:selected?SystemColors.HighlightText:SystemColors.ControlText)
                : enabled?Color.Empty:DialogTheme.Muted;
            if(enabled && bounds==hot && bounds.Width>4 && bounds.Height>4) {
                using(var brush=new SolidBrush(contrast?SystemColors.Highlight:Color.FromArgb(pressedItem==null?30:55,Color.White)))
                using(var path=DialogTheme.Round(Rectangle.Inflate(bounds,-2,-2),5)) g.FillPath(brush,path);
                if(contrast) ink=SystemColors.HighlightText;
            }
            int side=Math.Min(bounds.Height-4,(int)Math.Round(FontHeight*.84));
            UiIcons.Draw(g,icon,bounds.Left+(bounds.Width-side)/2,bounds.Top+(bounds.Height-side)/2,side,ink,
                contrast?SystemColors.Window:DialogTheme.Surface);
        }
        protected override void OnDrawSubItem(DrawListViewSubItemEventArgs e) {
            // In high contrast let Windows paint native text cells between the icons.
            if(VirtualMode && e.ColumnIndex!=0 && e.ColumnIndex!=Columns.Count-1) { e.DrawDefault=true; return; }
            bool selected=e.Item.Selected,contrast=SystemInformation.HighContrast;
            Color background=contrast?(selected?SystemColors.Highlight:SystemColors.Window):(selected?DialogTheme.Selection:DialogTheme.Surface);
            Color foreground=contrast?(selected?SystemColors.HighlightText:SystemColors.WindowText):DialogTheme.Text;
            using(var brush=new SolidBrush(background)) e.Graphics.FillRectangle(brush,e.Bounds);
            if(VirtualMode && e.ColumnIndex==0) {
                DrawColumnCheck(e.Graphics,e.Bounds,e.Item.Checked?CheckState.Checked:CheckState.Unchecked,Enabled);
                return;
            }
            if(!VirtualMode) {
                var text=e.Bounds;
                text.Width=ActionLeft-text.Left;
                DrawColumnText(e.Graphics,e.Item.Text,text,foreground);
            }
            DrawActions(e.Graphics,e.Bounds,e.ItemIndex,selected);
            if(selected && Focused) ControlPaint.DrawFocusRectangle(e.Graphics,e.Bounds,foreground,background);
        }
        internal virtual bool CanDelete(int index) { return true; }
        internal void DrawActions(Graphics g,Rectangle row,int index,bool selected) {
            int width=ActionWidth;
            var cell=new Rectangle(ActionLeft,row.Y,width,row.Height);
            if(HasActions) {
                DrawIcon(g,ButtonIcon.Edit,cell,ActionEnabled(ButtonIcon.Edit,index),selected);
                cell.X+=width;
                DrawIcon(g,ButtonIcon.Delete,cell,ActionEnabled(ButtonIcon.Delete,index),selected);
                cell.X+=width;
            }
            if(VirtualMode) DrawIcon(g,ButtonIcon.More,cell,Enabled,selected);
        }
        ButtonIcon ActionAt(Point point,out ListViewItem item,out Rectangle cell) {
            item=null; cell=Rectangle.Empty;
            if(!ClientRectangle.Contains(point)) return ButtonIcon.None;
            int left=ActionLeft,width=ActionWidth;
            if(point.X<left || point.X>=left+ActionCount*width) return ButtonIcon.None;
            item=HitTest(point).Item;
            if(item==null) return ButtonIcon.None;
            int slot=(point.X-left)/width;
            var row=item.Bounds;
            cell=new Rectangle(left+slot*width,row.Top,width,row.Height);
            return !HasActions || slot==2?ButtonIcon.More:slot==0?ButtonIcon.Edit:ButtonIcon.Delete;
        }
        bool ActionEnabled(ButtonIcon icon,int index) {
            return Enabled && (icon==ButtonIcon.More || (add.Enabled && (icon!=ButtonIcon.Delete || CanDelete(index))));
        }
        void SetHot(Rectangle cell,string text) {
            if(hot==cell) return;
            if(!hot.IsEmpty) Invalidate(hot);
            hot=cell;
            if(!hot.IsEmpty) Invalidate(hot);
            Cursor=hot.IsEmpty?Cursors.Default:Cursors.Hand;
            tips.SetToolTip(this,text);
        }
        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e);
            ListViewItem item; Rectangle cell;
            var icon=ActionAt(e.Location,out item,out cell);
            if(icon==ButtonIcon.None || !ActionEnabled(icon,item.Index)) SetHot(Rectangle.Empty,null);
            else SetHot(cell,icon==ButtonIcon.More?"More actions":icon==ButtonIcon.Edit?"Edit (F2)":"Delete (Del)");
        }
        protected override void OnMouseLeave(EventArgs e) { SetHot(Rectangle.Empty,null); base.OnMouseLeave(e); }
        protected override void OnMouseCaptureChanged(EventArgs e) {
            pressedItem=null;
            if(!hot.IsEmpty) Invalidate(hot);
            base.OnMouseCaptureChanged(e);
        }
        protected override void OnKeyDown(KeyEventArgs e) {
            if(CanAdd && e.KeyData==Keys.Insert) { e.SuppressKeyPress=true; add.PerformClick(); }
            else if(add!=null && SelectedIndices.Count==1 && (e.KeyData==Keys.F2 || e.KeyData==Keys.Delete)) {
                e.SuppressKeyPress=true;
                InvokeAction(e.KeyData==Keys.F2?ButtonIcon.Edit:ButtonIcon.Delete);
            } else base.OnKeyDown(e);
        }
        internal virtual void InvokeAction(ButtonIcon icon) {
            if(!add.Enabled || SelectedIndices.Count!=1) return;
            var command=icon==ButtonIcon.Edit?edit:delete;
            if(command.Enabled && (icon!=ButtonIcon.Delete || CanDelete(SelectedIndices[0]))) command.PerformClick();
        }
        protected int SortColumn=-1;
        protected bool Descending;
        protected override void OnColumnClick(ColumnClickEventArgs e) {
            base.OnColumnClick(e);
            if(!CanSortColumn(e.Column)) return;
            SelectSortColumn(e.Column,e.Column==SortColumn && !Descending);
            ApplyColumnSort();
        }
        protected void SelectSortColumn(int column,bool descending) {
            if(SortColumn>=0) Columns[SortColumn].Text=(string)Columns[SortColumn].Tag;
            Descending=descending;
            SortColumn=column;
            var header=Columns[SortColumn];
            header.Tag=header.Text;
            header.Text+=SortArrow;
        }
        protected virtual bool CanSortColumn(int column) { return column==0; }
        protected string SortArrow { get { return Descending?" \u25bc":" \u25b2"; } }
        protected virtual void ApplyColumnSort() {
            // Changing ListView.Sorting recreates the native window and flashes the empty tab.
            ListViewItemSorter=System.Collections.Generic.Comparer<ListViewItem>.Create((a,b)=>{
                int order=StringComparer.CurrentCultureIgnoreCase.Compare(a.Text,b.Text);
                return Descending ? -order : order;
            });
        }
        internal virtual void FitColumns() {
            if(Columns.Count==1 && Columns[0].Width!=ClientSize.Width) Columns[0].Width=ClientSize.Width;
            // Windows can retain a scrollbar from an intermediate width during resize.
            if(IsHandleCreated) ShowScrollBar(Handle,0 /* SB_HORZ */,false);
        }
        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); FitColumns(); }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); FitColumns(); }
        protected override void WndProc(ref Message m) {
            if(m.Msg==0x201 || m.Msg==0x203 || (m.Msg==0x202 && pressedItem!=null)) {
                int xy=unchecked((int)m.LParam.ToInt64());
                ListViewItem item; Rectangle cell;
                var icon=ActionAt(new Point((short)xy,(short)(xy>>16)),out item,out cell);
                if(m.Msg==0x202) {
                    // A refresh or a drag between press and release must never target a different row.
                    bool invoke=icon==pressedIcon && item==pressedItem && item.Selected;
                    Capture=false;
                    if(invoke) InvokeAction(icon);
                    return;
                }
                if(icon!=ButtonIcon.None) {
                    if(m.Msg==0x203 || !ActionEnabled(icon,item.Index)) return;
                    Focus();
                    item.Selected=item.Focused=true;
                    pressedItem=item; pressedIcon=icon; Capture=true;
                    Invalidate(cell);
                    return;
                }
            }
            if(m.Msg==0x003d /* WM_GETOBJECT */) {
                // SysListView32 already exposes native MSAA/UI Automation. The
                // Framework AccessibleObject bridge can block in COM marshaling
                // when an external accessibility client inspects a hosted list.
                // Keep the native provider, including virtual row text/selection.
                DefWndProc(ref m); return;
            }
            base.WndProc(ref m);
        }
    }
    public sealed class DialogMessageForm : DialogForm {
        public readonly Label MessageText=new Label();
        public readonly DialogButton CheckUpdates;
        public readonly DialogCheckBox AutoCheckUpdates;
        readonly SaveStatusLabel updateStatus;
        public void SetAvailableVersion(string version) {
            updateStatus.SetIdleText(String.IsNullOrEmpty(version)?"":"Version "+version+" available");
            updateStatus.ClearFeedback();
        }
        public void SetUpToDate(bool current) {
            if(current) updateStatus.ShowConfirmation("\u2713 Up to date");
            else updateStatus.ClearFeedback();
        }
        public DialogMessageForm(string message,MessageBoxButtons buttons) : this(message,buttons,null) {}
        public DialogMessageForm(string message,MessageBoxButtons buttons,string version) {
            Text="HDR Control"; Font=new Font("Segoe UI",10);
            AutoScaleDimensions=new SizeF(96,96); AutoScaleMode=AutoScaleMode.Dpi;
            StartPosition=FormStartPosition.CenterScreen; MinimizeBox=false; MaximizeBox=false;
            FormBorderStyle=FormBorderStyle.FixedDialog;
            int textHeight=TextRenderer.MeasureText(message,Font,new Size(512,0),TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix).Height;
            bool about=!String.IsNullOrEmpty(version);
            ClientSize=new Size(560,Math.Max(220,Math.Min(600,textHeight+160+(about?72:0))));
            int contentLeft=about?16:24;
            var title=DialogTheme.Heading("HDR Control",contentLeft,20,512);
            var body=new Panel {Bounds=new Rectangle(contentLeft,76,512,ClientSize.Height-160),AutoScroll=true,Anchor=AnchorStyles.Top|AnchorStyles.Bottom|AnchorStyles.Left|AnchorStyles.Right};
            MessageText.Text=message; MessageText.UseMnemonic=false; MessageText.AutoSize=true; MessageText.MaximumSize=new Size(490,0);
            if(about) {
                if(ApplicationIcon!=null) {
                    var logo=new PictureBox { Name="AboutIcon", Bounds=new Rectangle(contentLeft,14,48,48) };
                    logo.Paint+=delegate(object sender,PaintEventArgs e) {
                        using(var icon=new Icon(Icon,logo.Size)) e.Graphics.DrawIcon(icon,logo.ClientRectangle);
                    };
                    Controls.Add(logo);
                    title.SetBounds(logo.Right+8,logo.Top,body.Right-logo.Right-8,logo.Height);
                    title.TextAlign=ContentAlignment.MiddleLeft;
                }
                var column=new FlowLayoutPanel { AutoSize=true, FlowDirection=FlowDirection.TopDown, WrapContents=false };
                var versionRow=new FlowLayoutPanel { AutoSize=true, WrapContents=false, Margin=new Padding(0,0,0,12) };
                versionRow.Controls.Add(new Label { Name="VersionLabel", Text="Version: "+version, AutoSize=true, Margin=Padding.Empty });
                updateStatus=new SaveStatusLabel { Name="UpdateStatus", AutoSize=true, Margin=new Padding(8,0,0,0), Padding=new Padding(0,0,8,0) };
                versionRow.Controls.Add(updateStatus);
                column.Controls.Add(versionRow);
                MessageText.Margin=Padding.Empty;
                column.Controls.Add(MessageText);
                var github=new LinkLabel {
                    Name="GitHubLink", Text="View on GitHub", AccessibleRole=AccessibleRole.Link,
                    AutoSize=true, UseCompatibleTextRendering=false, LinkBehavior=LinkBehavior.AlwaysUnderline, Margin=new Padding(0,8,0,0)
                };
                if(!SystemInformation.HighContrast) {
                    github.LinkColor=DialogTheme.Accent;
                    github.ActiveLinkColor=DialogTheme.Text;
                }
                github.LinkClicked+=delegate {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://github.com/notuxius/hdr-control") { UseShellExecute=true });
                };
                column.Controls.Add(github);
                body.Controls.Add(column);
            } else body.Controls.Add(MessageText);
            var footer=new TableLayoutPanel {Dock=DockStyle.Bottom,Height=72,Padding=new Padding(16),RowCount=1};
            DialogResult[] results;
            switch(buttons) {
                case MessageBoxButtons.OK: results=new[]{DialogResult.OK}; break;
                case MessageBoxButtons.OKCancel: results=new[]{DialogResult.OK,DialogResult.Cancel}; break;
                case MessageBoxButtons.YesNo: results=new[]{DialogResult.Yes,DialogResult.No}; break;
                case MessageBoxButtons.YesNoCancel: results=new[]{DialogResult.Yes,DialogResult.No,DialogResult.Cancel}; break;
                case MessageBoxButtons.RetryCancel: results=new[]{DialogResult.Retry,DialogResult.Cancel}; break;
                default: throw new ArgumentOutOfRangeException("buttons");
            }
            footer.ColumnCount=results.Length+(about?2:1);
            if(about) {
                footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                CheckUpdates=new DialogButton(ButtonIcon.Update) { Text="Check for updates", Size=new Size(196,36), Margin=Padding.Empty };
                footer.Controls.Add(CheckUpdates,0,0);
                footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                AutoCheckUpdates=new DialogCheckBox { Text="Check daily for updates", Size=new Size(188,36), Margin=new Padding(8,0,0,0) };
                footer.Controls.Add(AutoCheckUpdates,1,0);
            }
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            for(int i=0;i<results.Length;i++) {
                if(!about || i>0) footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                var icon=ButtonIcon.None;
                if(results[i]==DialogResult.Yes || results[i]==DialogResult.OK) icon=ButtonIcon.Confirm;
                else if(results[i]==DialogResult.Retry) icon=ButtonIcon.Refresh;
                else if(results[i]==DialogResult.No || results[i]==DialogResult.Cancel) icon=ButtonIcon.Close;
                var button=new DialogButton(icon) {Text=results[i].ToString(),DialogResult=results[i],Size=new Size(104,36),Margin=new Padding(6,0,0,0),TabIndex=i};
                if(about) button.Anchor=AnchorStyles.Top|AnchorStyles.Right;
                footer.Controls.Add(button,i+(about?2:1),0);
                if(i==0) AcceptButton=button;
                if(i==results.Length-1) CancelButton=button;
            }
            Controls.AddRange(new Control[]{title,body,footer}); DialogTheme.Apply(this);
            Load+=delegate {
                var area=Screen.FromControl(this).WorkingArea;
                if(about) {
                    Width=Math.Min(Width,area.Width);
                    ActiveControl=(Control)AcceptButton;
                }
                if(Height>area.Height-32) Height=Math.Max(180,area.Height-32);
            };
        }
    }
    public sealed class DialogCheckBox : CheckBox {
        bool hovering;
        internal static int LabelInset(Font font) { return (int)(32*(font.Size/10f)); }
        public DialogCheckBox() {
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
            Cursor=Cursors.Hand;
        }
        protected override void OnMouseEnter(EventArgs e) { hovering=true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovering=false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e) {
            if(SystemInformation.HighContrast) { base.OnPaint(e); return; }
            using(var brush=new SolidBrush(BackColor)) e.Graphics.FillRectangle(brush,ClientRectangle);
            float scale=Font.Size/10f,side=18*scale;
            DialogTheme.DrawCheck(e.Graphics,new RectangleF(4*scale,(Height-side)/2,side,side),CheckState,Enabled,hovering,Focused && ShowFocusCues);
            int inset=LabelInset(Font);
            var label=new Rectangle(inset,0,Math.Max(0,Width-inset),Height);
            TextRenderer.DrawText(e.Graphics,Text,Font,label,Enabled?ForeColor:DialogTheme.Muted,
                TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|(ShowKeyboardCues?TextFormatFlags.Default:TextFormatFlags.HidePrefix));
        }
    }
    public sealed class DialogCheckedListBox : CheckedListBox {
        int hoverIndex=-1;
        public DialogCheckedListBox() {
            // Our rows paint their own backgrounds. Don't erase them before a hover repaint.
            SetStyle(ControlStyles.Opaque,!SystemInformation.HighContrast);
            CheckOnClick=true; Cursor=Cursors.Hand;
        }
        public override int ItemHeight {
            get { return SystemInformation.HighContrast?base.ItemHeight:Math.Max(Font.Height+12,(int)Math.Round(34*Font.Size/10f)); }
            set { base.ItemHeight=value; }
        }
        protected override void OnMouseMove(MouseEventArgs e) {
            int index=IndexFromPoint(e.Location); if(index!=hoverIndex) { hoverIndex=index; Invalidate(); }
            base.OnMouseMove(e);
        }
        protected override void OnMouseLeave(EventArgs e) { hoverIndex=-1; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
        protected override void WndProc(ref Message m) {
            if(m.Msg==0x14 && !SystemInformation.HighContrast && DialogTheme.EraseListBackground(this,ref m)) return;
            base.WndProc(ref m);
        }
        protected override void OnDrawItem(DrawItemEventArgs e) {
            if(SystemInformation.HighContrast) { base.OnDrawItem(e); return; }
            DialogTheme.DrawBufferedRow(e,DrawRow);
        }
        void DrawRow(DrawItemEventArgs e) {
            bool selected=(e.State&DrawItemState.Selected)!=0,focused=(e.State&DrawItemState.Focus)!=0 && Focused;
            e.Graphics.Clear(Enabled && (selected || e.Index==hoverIndex)?DialogTheme.Selection:BackColor);
            if(e.Index<0 || e.Index>=Items.Count) return;
            int inset=DialogTheme.ColumnInset(FontHeight),side=FontHeight;
            DialogTheme.DrawCheck(e.Graphics,new RectangleF(inset,(e.Bounds.Height-side)/2,side,side),GetItemCheckState(e.Index),Enabled,e.Index==hoverIndex,focused && ShowFocusCues);
            var label=Rectangle.FromLTRB(2*inset+side,0,e.Bounds.Right-inset,e.Bounds.Bottom);
            TextRenderer.DrawText(e.Graphics,GetItemText(Items[e.Index]),Font,label,Enabled?ForeColor:DialogTheme.Muted,DialogTheme.ColumnText);
        }
    }
    public sealed class DialogSlider : TrackBar {
        [StructLayout(LayoutKind.Sequential)] struct NativeRect { public int Left,Top,Right,Bottom; }
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window,int message,IntPtr wparam,ref NativeRect rect);
        [DllImport("user32.dll",EntryPoint="SendMessageW")] static extern IntPtr SendValue(IntPtr window,int message,IntPtr wparam,IntPtr lparam);
        bool hovering;
        internal bool Preview;
        public DialogSlider() {
            AutoSize=false; TickStyle=TickStyle.None; Cursor=Cursors.Hand;
            UpdatePaintStyle();
        }
        internal static void AddBrightnessRow(Control parent,TrackBar slider,Rectangle bounds,string name,Action<int> step=null) {
            const int side=32;
            slider.Maximum=100; slider.LargeChange=10; slider.AccessibleName=name;
            slider.SetBounds(bounds.Left+side,bounds.Top,bounds.Width-2*side,bounds.Height);
            if(step==null) step=delta=>slider.Value=Math.Max(0,Math.Min(100,slider.Value+delta));
            var minus=new DialogButton {Text="\u2212",StepGlyph=-1,AccessibleName="Decrease "+name};
            var plus=new DialogButton {Text="+",StepGlyph=1,AccessibleName="Increase "+name,Anchor=AnchorStyles.Top|AnchorStyles.Right};
            minus.SetBounds(bounds.Left,bounds.Top,side,bounds.Height);
            plus.SetBounds(bounds.Right-side,bounds.Top,side,bounds.Height);
            minus.Click+=delegate { step(-1); };
            plus.Click+=delegate { step(1); };
            slider.EnabledChanged+=delegate { minus.Enabled=plus.Enabled=slider.Enabled; };
            parent.Controls.AddRange(new Control[]{minus,slider,plus});
            // Switching modes can temporarily collapse the card to zero width.
            plus.LocationChanged+=delegate { slider.Width=Math.Max(0,plus.Left-slider.Left); };
        }
        void UpdatePaintStyle() {
            // Present the background, track and thumb together. High contrast uses the native trackbar.
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,
                !SystemInformation.HighContrast);
        }
        protected override void OnSystemColorsChanged(EventArgs e) { UpdatePaintStyle(); base.OnSystemColorsChanged(e); Invalidate(); }
        protected override CreateParams CreateParams { get { var cp=base.CreateParams; cp.Style|=0x40; return cp; } }
        void SizeThumb() { if(IsHandleCreated) SendValue(Handle,0x41b,(IntPtr)(int)Math.Round(30*Font.Size/10f),IntPtr.Zero); }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); SizeThumb(); }
        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); SizeThumb(); Invalidate(); }
        protected override void OnMouseEnter(EventArgs e) { hovering=true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovering=false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
        protected override void OnValueChanged(EventArgs e) { base.OnValueChanged(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e) {
            var g=e.Graphics;
            var thumb=new NativeRect(); var channel=new NativeRect();
            SendMessage(Handle,0x419,IntPtr.Zero,ref thumb); SendMessage(Handle,0x41a,IntPtr.Zero,ref channel);
            float scale=Font.Size/10f,x=(thumb.Left+thumb.Right)/2f,y=(ClientSize.Height-1)/2f;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            // Keep the native horizontal geometry so dragging and page steps line up with the drawing.
            using(var track=new Pen(DialogTheme.Border,5*scale)) {
                track.StartCap=track.EndCap=LineCap.Round; g.DrawLine(track,channel.Left,y,channel.Right,y);
            }
            if(!Preview && x>channel.Left) using(var fill=new Pen(Enabled?DialogTheme.Accent:DialogTheme.Muted,5*scale)) {
                fill.StartCap=fill.EndCap=LineCap.Round; g.DrawLine(fill,channel.Left,y,x,y);
            }
            float diameter=Math.Min(thumb.Right-thumb.Left,thumb.Bottom-thumb.Top),radius=diameter/2f;
            if(Enabled && (hovering || Focused)) using(var brush=new SolidBrush(DialogTheme.Selection)) g.FillEllipse(brush,x-radius-4*scale,y-radius-4*scale,diameter+8*scale,diameter+8*scale);
            using(var brush=new SolidBrush(Enabled && !Preview?DialogTheme.Accent:DialogTheme.Muted)) g.FillEllipse(brush,x-radius,y-radius,diameter,diameter);
            using(var brush=new SolidBrush(BackColor)) g.FillEllipse(brush,x-3*scale,y-3*scale,6*scale,6*scale);
            if(Focused && ShowFocusCues) using(var pen=new Pen(DialogTheme.Accent,Math.Max(1,scale))) g.DrawEllipse(pen,x-radius-4*scale,y-radius-4*scale,diameter+8*scale,diameter+8*scale);
        }
    }
    // Keep the native combo box's keyboard, selection, and accessibility behavior,
    // while painting the whole closed field (including the native arrow area).
    public sealed class DialogComboBox : ComboBox {
        enum JoinedEdge { None, Top, Bottom }
        [StructLayout(LayoutKind.Sequential)] struct NativeRect { public int Left,Top,Right,Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct ComboInfo {
            public int Size; public NativeRect Item,Button; public int State;
            public IntPtr Combo,Edit,List;
        }
        [StructLayout(LayoutKind.Sequential)] struct WindowPosition {
            public IntPtr Window,InsertAfter;
            public int X,Y,Width,Height;
            public uint Flags;
        }
        [DllImport("user32.dll")] static extern bool GetComboBoxInfo(IntPtr handle,ref ComboInfo info);
        [DllImport("user32.dll")] static extern IntPtr GetWindowDC(IntPtr handle);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr handle,IntPtr dc);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr handle,out NativeRect rect);
        sealed class PopupFrame : NativeWindow {
            const uint noSize=0x0001,noMove=0x0002,noZOrder=0x0004,noActivate=0x0010,showWindow=0x0040;
            [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr window,int index);
            [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr window,int index,int value);
            [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);
            [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr window,IntPtr region,bool redraw);
            [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
            [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window,int command);
            [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr handle);
            [DllImport("uxtheme.dll",CharSet=CharSet.Unicode)] static extern int SetWindowTheme(IntPtr window,string application,string classes);
            readonly DialogComboBox owner;
            Size roundedSize;
            float roundedFontSize;
            JoinedEdge edge,roundedEdge;
            bool showWhenPositioned;
            internal JoinedEdge FieldEdge {
                get { return edge==JoinedEdge.Top?JoinedEdge.Bottom:edge==JoinedEdge.Bottom?JoinedEdge.Top:JoinedEdge.None; }
            }
            internal PopupFrame(DialogComboBox owner) { this.owner=owner; }
            internal void Attach(IntPtr window) {
                if(Handle==window) return;
                if(Handle!=IntPtr.Zero) ReleaseHandle();
                AssignHandle(window); roundedSize=Size.Empty; edge=JoinedEdge.None; showWhenPositioned=false;
                if(SystemInformation.HighContrast) return;
                // Remove the native light frame before the first animation or
                // paint, rather than covering it after it has reached the screen.
                SetWindowLong(Handle,-16,GetWindowLong(Handle,-16)&~0x00800000); // WS_BORDER
                SetWindowLong(Handle,-20,GetWindowLong(Handle,-20)&~0x00000200); // WS_EX_CLIENTEDGE
                SetWindowTheme(Handle,"DarkMode_Explorer",null);
                DialogForm.DisableWindowTransitions(Handle);
                SetWindowPos(Handle,IntPtr.Zero,0,0,0,0,0x0037); // FRAMECHANGED, no move/size/activate/z-order
            }
            JoinedEdge FindEdge(Rectangle field,int y,int width,int height) {
                var work=Screen.FromHandle(owner.Handle).WorkingArea;
                if(width!=field.Width || height<=0 || !work.Contains(field)) return JoinedEdge.None;
                bool fitsAbove=field.Top-height>=work.Top, fitsBelow=field.Bottom+height<=work.Bottom;
                if(fitsAbove && (y<field.Top || !fitsBelow)) return JoinedEdge.Bottom;
                return fitsBelow?JoinedEdge.Top:JoinedEdge.None;
            }
            void JoinField(IntPtr position) {
                if(!owner.DroppedDown || IsWindowVisible(Handle)) return;
                var next=(WindowPosition)Marshal.PtrToStructure(position,typeof(WindowPosition));
                bool showing=(next.Flags&showWindow)!=0;
                if(!showing && (next.Flags&(noSize|noMove))==(noSize|noMove)) return;
                // After placing the hidden list, Windows sizes it to whole rows.
                // Show that final frame before the combo box starts its native slide.
                const uint sizing=noMove|noZOrder|noActivate;
                if((next.Flags&(sizing|noSize|showWindow))==sizing) showWhenPositioned=true;
                NativeRect rect;
                if(!GetWindowRect(Handle,out rect)) return;
                if((next.Flags&noSize)!=0) { next.Width=rect.Right-rect.Left; next.Height=rect.Bottom-rect.Top; }
                var field=owner.RectangleToScreen(owner.ClientRectangle);
                int x=(next.Flags&noMove)!=0?rect.Left:next.X,y=(next.Flags&noMove)!=0?rect.Top:next.Y;
                edge=FindEdge(field,y,next.Width,next.Height);
                if(edge!=JoinedEdge.None) {
                    int joinedY=edge==JoinedEdge.Top?field.Bottom:field.Top-next.Height;
                    if(x!=field.Left || y!=joinedY) {
                        next.X=field.Left; next.Y=joinedY; next.Flags&=~noMove;
                        Marshal.StructureToPtr(next,position,false);
                    }
                }
                if(showing) { owner.Invalidate(); owner.Update(); }
            }
            void UpdateShape() {
                NativeRect rect;
                if(!GetWindowRect(Handle,out rect)) return;
                var size=new Size(rect.Right-rect.Left,rect.Bottom-rect.Top);
                if(size.Width<2 || size.Height<2 || (size==roundedSize && owner.Font.Size==roundedFontSize && edge==roundedEdge)) return;
                roundedSize=size; roundedFontSize=owner.Font.Size; roundedEdge=edge;
                using(var g=Graphics.FromHwnd(Handle))
                // The window region must include the stroke and its antialiased corners.
                using(var path=owner.Outline(size,edge,padding:1))
                using(var region=new Region(path)) {
                    region.Intersect(new Rectangle(Point.Empty,size));
                    IntPtr native=region.GetHrgn(g);
                    // Windows owns the region only when SetWindowRgn succeeds.
                    if(SetWindowRgn(Handle,native,true)==0) DeleteObject(native);
                }
            }
            void PaintFrame(IntPtr dc) {
                if(dc!=IntPtr.Zero) using(var g=Graphics.FromHdc(dc)) PaintFrame(g,Point.Empty);
            }
            internal void PaintFrame(Graphics g,Point origin) {
                if(roundedSize.IsEmpty) return;
                g.TranslateTransform(-origin.X,-origin.Y);
                using(var path=owner.Outline(roundedSize,edge))
                using(var pen=new Pen(edge==JoinedEdge.None?DialogTheme.Border:DialogTheme.Accent)) {
                    g.SmoothingMode=SmoothingMode.AntiAlias; g.DrawPath(pen,path);
                }
            }
            protected override void WndProc(ref Message m) {
                if(SystemInformation.HighContrast) { base.WndProc(ref m); return; }
                if(m.Msg==0x46) JoinField(m.LParam); // WM_WINDOWPOSCHANGING
                if(m.Msg==0x14 && m.WParam!=IntPtr.Zero) { // WM_ERASEBKGND
                    // Visible popup rows cover the client area. Keep them until their buffers are ready.
                    if(!IsWindowVisible(Handle) || owner.Items.Count==0)
                        using(var g=Graphics.FromHdc(m.WParam)) g.Clear(DialogTheme.Surface);
                    m.Result=(IntPtr)1; return;
                }
                base.WndProc(ref m);
                if(m.Msg==0x47) { // WM_WINDOWPOSCHANGED
                    bool show=showWhenPositioned;
                    showWhenPositioned=false;
                    UpdateShape();
                    if(show && owner.DroppedDown && !IsWindowVisible(Handle)) {
                        owner.Invalidate(); owner.Update();
                        ShowWindow(Handle,8); // SW_SHOWNA
                    }
                }
                if(m.Msg==0x317 && m.WParam!=IntPtr.Zero) { PaintFrame(m.WParam); return; } // WM_PRINT
                if(m.Msg!=0x85 && m.Msg!=0xf) return;
                IntPtr dc=GetWindowDC(Handle); if(dc==IntPtr.Zero) return;
                try { PaintFrame(dc); } finally { ReleaseDC(Handle,dc); }
            }
        }
        readonly PopupFrame popup;
        bool hovering,popupCommitted;
        int? popupSelection;
        // Native list navigation can report a preview row as SelectedIndex.
        internal int ValueIndex { get { return popupSelection ?? SelectedIndex; } }
        public override int SelectedIndex {
            get { return base.SelectedIndex; }
            set {
                if(popupSelection.HasValue && DroppedDown) {
                    if(value==popupSelection.Value) return;
                    DroppedDown=false;
                }
                base.SelectedIndex=value;
            }
        }
        public DialogComboBox() {
            popup=new PopupFrame(this);
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,!SystemInformation.HighContrast);
            DropDownStyle=ComboBoxStyle.DropDownList; DrawMode=DrawMode.OwnerDrawFixed;
            FlatStyle=FlatStyle.Flat; MaxDropDownItems=10; IntegralHeight=true;
            BackColor=DialogTheme.Surface; ForeColor=DialogTheme.Text; Cursor=Cursors.Hand;
            UpdateMetrics();
        }
        int Px(float value) { return (int)Math.Round(value*Font.Size/10f); }
        int FieldPadding { get { return Px(48); } }
        int RowPadding { get { return Px(40); } }
        internal void FitItems() {
            int widest=0;
            foreach(object item in Items)
                widest=Math.Max(widest,TextRenderer.MeasureText(GetItemText(item),Font,Size.Empty,TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix).Width);
            int scroll=Items.Count>MaxDropDownItems ? SystemInformation.VerticalScrollBarWidth : 0;
            Width=widest+Math.Max(FieldPadding,RowPadding+scroll)+Px(8);
        }
        GraphicsPath Outline(Size size,JoinedEdge joined,int padding=0) {
            // GDI+ centers a one-pixel stroke on integer coordinates.
            var bounds=new RectangleF(0,0,size.Width-1,size.Height-1);
            float radius=Math.Min(7*Font.Size/10f,Math.Min(bounds.Width,bounds.Height)/2)+padding;
            bounds.Inflate(padding,padding);
            if(joined==JoinedEdge.None) return DialogTheme.Round(bounds,radius);
            float left=bounds.Left,right=bounds.Right,bottom=bounds.Bottom,d=2*radius;
            var path=new GraphicsPath();
            // Fill and window-region clipping close the path. Stroking leaves the shared edge open.
            path.AddLine(left,-1,left,bottom-d/2);
            path.AddArc(left,bottom-d,d,d,180,-90);
            path.AddArc(right-d,bottom-d,d,d,90,-90);
            path.AddLine(right,bottom-d/2,right,-1);
            if(joined==JoinedEdge.Bottom)
                using(var flip=new Matrix(1,0,0,-1,0,size.Height-1)) path.Transform(flip);
            return path;
        }
        void AttachPopup() {
            var info=new ComboInfo {Size=Marshal.SizeOf(typeof(ComboInfo))};
            if(popup!=null && GetComboBoxInfo(Handle,ref info) && info.List!=IntPtr.Zero) popup.Attach(info.List);
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); AttachPopup(); FitItems(); }
        void UpdateMetrics() { ItemHeight=Math.Max(Font.Height+8,Px(30)); }
        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); UpdateMetrics(); if(IsHandleCreated) FitItems(); }
        protected override void OnMouseEnter(EventArgs e) { hovering=true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovering=false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
        protected override void OnVisibleChanged(EventArgs e) {
            if(!Visible) hovering=false;
            base.OnVisibleChanged(e);
        }
        protected override void OnSelectedIndexChanged(EventArgs e) {
            if(!popupSelection.HasValue) base.OnSelectedIndexChanged(e);
            Invalidate();
        }
        protected override void OnDropDown(EventArgs e) {
            popupSelection=SelectedIndex;
            popupCommitted=false;
            AttachPopup();
            base.OnDropDown(e); Invalidate();
        }
        protected override void OnSelectionChangeCommitted(EventArgs e) {
            popupCommitted=true;
            base.OnSelectionChangeCommitted(e);
        }
        protected override void OnDropDownClosed(EventArgs e) {
            int committed=SelectedIndex;
            if(popupSelection.HasValue) {
                int previous=popupSelection.Value;
                if(!popupCommitted && committed!=previous) base.SelectedIndex=previous;
                popupSelection=null;
                if(popupCommitted && committed!=previous) base.OnSelectedIndexChanged(EventArgs.Empty);
            }
            hovering=Visible && ClientRectangle.Contains(PointToClient(Cursor.Position));
            Invalidate(); Update();
            base.OnDropDownClosed(e);
        }
        protected override void OnHandleDestroyed(EventArgs e) {
            popupSelection=null;
            if(popup!=null && popup.Handle!=IntPtr.Zero) popup.ReleaseHandle();
            base.OnHandleDestroyed(e);
        }
        protected override void OnDrawItem(DrawItemEventArgs e) {
            if(SystemInformation.HighContrast) {
                e.DrawBackground();
                TextRenderer.DrawText(e.Graphics,e.Index<0?Text:GetItemText(Items[e.Index]),Font,e.Bounds,SystemColors.ControlText,TextFormatFlags.VerticalCenter);
                e.DrawFocusRectangle(); return;
            }
            if((e.State&DrawItemState.ComboBoxEdit)!=0) return;
            DialogTheme.DrawBufferedRow(e,row=>{
                DrawPopupRow(row);
                // Native hover updates can redraw one row without sending WM_PAINT.
                popup.PaintFrame(row.Graphics,e.Bounds.Location);
            });
        }
        void DrawPopupRow(DrawItemEventArgs e) {
            e.Graphics.Clear(DialogTheme.Surface);
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            bool selected=e.Index>=0 && e.Index==ValueIndex;
            bool preview=e.Index>=0 && (e.State&DrawItemState.Selected)!=0;
            if(selected || preview) {
                var row=Rectangle.Inflate(e.Bounds,-Px(3),-Px(2));
                using(var path=DialogTheme.Round(row,Px(5)))
                using(var brush=new SolidBrush(selected?DialogTheme.Selection:ControlPaint.Light(DialogTheme.Surface,.13f))) e.Graphics.FillPath(brush,path);
            }
            var bounds=e.Bounds; bounds.X+=Px(12); bounds.Width-=RowPadding;
            TextRenderer.DrawText(e.Graphics,e.Index<0?Text:GetItemText(Items[e.Index]),Font,bounds,Enabled?DialogTheme.Text:DialogTheme.Muted,
                TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
            if(selected) {
                float x=e.Bounds.Right-Px(20),y=e.Bounds.Top+e.Bounds.Height/2f;
                using(var pen=new Pen(DialogTheme.Accent,Math.Max(1.5f,Px(1.5f)))) {
                    pen.StartCap=pen.EndCap=LineCap.Round; pen.LineJoin=LineJoin.Round;
                    e.Graphics.DrawLines(pen,new PointF[]{new PointF(x-Px(4),y),new PointF(x-Px(1),y+Px(3)),new PointF(x+Px(5),y-Px(3))});
                }
            }
        }
        void PaintField(Graphics g) {
            if(Width<4 || Height<4) return;
            using(var background=new SolidBrush(Parent==null?DialogTheme.Background:Parent.BackColor)) g.FillRectangle(background,ClientRectangle);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            Color edge=Enabled && (Focused || DroppedDown)?DialogTheme.Accent:hovering && Enabled?DialogTheme.Muted:DialogTheme.Border;
            var joined=DroppedDown?popup.FieldEdge:JoinedEdge.None;
            using(var path=Outline(ClientSize,joined))
            using(var fill=new SolidBrush(DialogTheme.Surface)) using(var pen=new Pen(edge)) { g.FillPath(fill,path); g.DrawPath(pen,path); }
            var bounds=new Rectangle(Px(12),0,Math.Max(0,Width-FieldPadding),Height);
            int index=ValueIndex;
            string label=index>=0 && index<Items.Count ? GetItemText(Items[index]) : "";
            TextRenderer.DrawText(g,label,Font,bounds,Enabled?DialogTheme.Text:DialogTheme.Muted,
                TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
            float x=Width-Px(20),y=Height/2f; float direction=DroppedDown?-1:1;
            using(var pen=new Pen(Enabled?DialogTheme.Muted:DialogTheme.Border,Math.Max(1.5f,Px(1.5f)))) {
                pen.StartCap=pen.EndCap=LineCap.Round; pen.LineJoin=LineJoin.Round;
                g.DrawLines(pen,new PointF[]{new PointF(x-Px(4),y-direction*Px(2)),new PointF(x,y+direction*Px(2)),new PointF(x+Px(4),y-direction*Px(2))});
            }
        }
        protected override void OnPaint(PaintEventArgs e) {
            if(SystemInformation.HighContrast) base.OnPaint(e); else PaintField(e.Graphics);
        }
        protected override void WndProc(ref Message m) {
            if(!SystemInformation.HighContrast && (m.Msg==0x317 || m.Msg==0x318) && m.WParam!=IntPtr.Zero) {
                using(var g=Graphics.FromHdc(m.WParam)) PaintField(g);
                return;
            }
            base.WndProc(ref m);
        }
    }
    internal enum ButtonIcon {
        None, EnableHdr, DisableHdr, Add, Brightness, Browse, Calibration, Close, Crosshair,
        Copy, Delete, Edit, More, Location, Night, Play, Pause, Refresh, Save, Settings,
        Update, Equalizer, Game, Keyboard, List, Monitor, Package, Search,
        Confirm, About, Exit, Download, Status, Waiting, Unavailable
    }
    // Draw the same 16-unit artwork in menus, tabs, buttons and schedule cards.
    internal static class UiIcons {
        enum Tone { Teal, Gold, Coral }
        static Tone Palette(ButtonIcon icon,string status,bool dialogButton) {
            if(status=="HDR: Disabled") return Tone.Gold;
            if(status=="HDR: Enabled" || status=="HDR: Mixed") return Tone.Teal;
            switch(icon) {
                case ButtonIcon.DisableHdr: case ButtonIcon.Pause: case ButtonIcon.Brightness:
                    return dialogButton?Tone.Teal:Tone.Gold;
                case ButtonIcon.Delete: case ButtonIcon.Exit: case ButtonIcon.Unavailable: return Tone.Coral;
                default: return Tone.Teal;
            }
        }
        static Brush Fill(Tone tone,Color flat) {
            if(!flat.IsEmpty) return new SolidBrush(flat);
            // Match the top-left highlight and shaded lower edge of the tray gear.
            var start=new PointF(4,-2); var end=new PointF(12,18);
            switch(tone) {
                case Tone.Gold: return new LinearGradientBrush(start,end,Color.FromArgb(255,246,148),Color.FromArgb(235,135,8));
                case Tone.Coral: return new LinearGradientBrush(start,end,Color.FromArgb(255,173,159),Color.FromArgb(193,38,74));
                default: return new LinearGradientBrush(start,end,Color.FromArgb(116,255,217),Color.FromArgb(0,128,146));
            }
        }
        internal static void Draw(Graphics g,ButtonIcon icon,int left,int top,int side,Color flat,Color background,string status=null,bool dialogButton=false) {
            if(side<=0 || icon==ButtonIcon.None) return;
            var saved=g.Save();
            try {
                g.TranslateTransform(left,top);
                g.ScaleTransform(side/16f,side/16f);
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.PixelOffsetMode=PixelOffsetMode.Half;
                var tone=Palette(icon,status,dialogButton);
                bool mixed=status=="HDR: Mixed";
                for(int half=0;half<(mixed?2:1);half++) {
                    // Split the entire symbol so it stays legible in monochrome too.
                    bool reverse=half==1 && !flat.IsEmpty;
                    var layer=g.Save();
                    if(mixed) g.SetClip(new RectangleF(half*8,0,8,16),CombineMode.Intersect);
                    using(var fill=Fill(half==0?tone:Tone.Gold,reverse?background:flat))
                    using(var ink=new SolidBrush(flat.IsEmpty?Color.FromArgb(11,36,60):reverse?flat:background))
                    using(var light=new SolidBrush(flat.IsEmpty?Color.FromArgb(239,255,252):reverse?background:flat))
                        Paint(g,icon,fill,ink,light,status!=null);
                    g.Restore(layer);
                }
            } finally { g.Restore(saved); }
        }
        static void Box(Graphics g,Brush brush,float x,float y,float w,float h,float radius) {
            using(var path=DialogTheme.Round(new RectangleF(x,y,w,h),radius)) g.FillPath(brush,path);
        }
        static Pen Stroke(Brush brush,float width) {
            return new Pen(brush,width) { StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round };
        }
        static void Sparkle(Graphics g,Brush brush,float x,float y,float r) {
            using(var p=new GraphicsPath()) {
                float d=r*.24f;
                p.AddBezier(x,y-r,x+d,y-d,x+d,y-d,x+r,y);
                p.AddBezier(x+r,y,x+d,y+d,x+d,y+d,x,y+r);
                p.AddBezier(x,y+r,x-d,y+d,x-d,y+d,x-r,y);
                p.AddBezier(x-r,y,x-d,y-d,x-d,y-d,x,y-r);
                g.FillPath(brush,p);
            }
        }
        static void Gear(Graphics g,Brush brush) {
            using(var gear=new GraphicsPath(FillMode.Winding))
            using(var tooth=DialogTheme.Round(new RectangleF(6.3f,.1f,3.4f,4),.75f))
            using(var turn=new Matrix()) {
                gear.AddEllipse(1.5f,1.5f,13,13);
                turn.RotateAt(60,new PointF(8,8));
                for(int i=0;i<6;i++) { gear.AddPath(tooth,false); tooth.Transform(turn); }
                g.FillPath(brush,gear);
            }
        }
        static void Check(Graphics g,Brush brush,float width) {
            using(var p=Stroke(brush,width))
                g.DrawLines(p,new[]{new PointF(5,8),new PointF(7,10),new PointF(11,5.8f)});
        }
        static void Refresh(Graphics g,Brush fill) {
            using(var p=Stroke(fill,2.1f)) {
                g.DrawArc(p,2,2,12,12,188,132);
                g.DrawArc(p,2,2,12,12,8,132);
            }
            g.FillPolygon(fill,new[]{new PointF(14,1),new PointF(14,6.5f),new PointF(8.5f,6.5f)});
            g.FillPolygon(fill,new[]{new PointF(2,15),new PointF(2,9.5f),new PointF(7.5f,9.5f)});
        }
        static void Paint(Graphics g,ButtonIcon icon,Brush fill,Brush ink,Brush light,bool status) {
            switch(icon) {
                case ButtonIcon.Settings: case ButtonIcon.EnableHdr: case ButtonIcon.DisableHdr:
                    Gear(g,fill);
                    g.FillEllipse(ink,3.25f,3.25f,9.5f,9.5f);
                    if(icon==ButtonIcon.Settings) Sparkle(g,light,8,8,4);
                    else if(icon==ButtonIcon.EnableHdr) Check(g,light,1.8f);
                    else Box(g,light,4.6f,7,6.8f,2,1);
                    break;
                case ButtonIcon.Status: case ButtonIcon.Play: case ButtonIcon.Pause:
                case ButtonIcon.Waiting: case ButtonIcon.Unavailable:
                    if(status) g.FillEllipse(fill,.25f,.25f,15.5f,15.5f);
                    else {
                        Gear(g,fill);
                        g.FillEllipse(ink,3,3,10,10);
                    }
                    var mark=status?ink:light;
                    if(icon==ButtonIcon.Play)
                        g.FillPolygon(mark,new[]{new PointF(6,4.5f),new PointF(11.8f,8),new PointF(6,11.5f)});
                    else if(icon==ButtonIcon.Pause) {
                        Box(g,mark,5,5,2,6,.45f); Box(g,mark,9,5,2,6,.45f);
                    } else if(icon==ButtonIcon.Waiting) {
                        g.TranslateTransform(2.5f,2.5f); g.ScaleTransform(.6875f,.6875f);
                        Refresh(g,ink);
                    } else if(icon==ButtonIcon.Unavailable) {
                        using(var p=Stroke(ink,2.2f)) { g.DrawLine(p,5,5,11,11); g.DrawLine(p,5,11,11,5); }
                    }
                    break;
                case ButtonIcon.Refresh: case ButtonIcon.Update:
                    Refresh(g,fill);
                    break;
                case ButtonIcon.Monitor:
                    Box(g,fill,.25f,1.5f,15.5f,10.5f,1.7f);
                    Box(g,ink,2,3,12,7.5f,.8f);
                    Sparkle(g,light,8,6.75f,3.4f);
                    g.FillRectangle(fill,6,11,4,3);
                    Box(g,fill,3.5f,13,9,2,1);
                    break;
                case ButtonIcon.About:
                    g.FillEllipse(fill,.5f,.5f,15,15);
                    g.FillEllipse(ink,6.7f,3,2.6f,2.6f);
                    Box(g,ink,6.9f,6.6f,2.2f,6.1f,1);
                    break;
                case ButtonIcon.Exit:
                    using(var p=Stroke(fill,2.4f)) {
                        g.DrawArc(p,1.8f,1.8f,12.4f,12.4f,-49,278);
                        g.DrawLine(p,8,1.4f,8,7.4f);
                    }
                    break;
                case ButtonIcon.Download:
                    using(var p=Stroke(fill,2.2f)) {
                        g.DrawLine(p,8,1.5f,8,10);
                        g.DrawLines(p,new[]{new Point(4,6),new Point(8,10),new Point(12,6)});
                        g.DrawLines(p,new[]{new PointF(1.5f,10.5f),new PointF(1.5f,14),new PointF(14.5f,14),new PointF(14.5f,10.5f)});
                    }
                    break;
                case ButtonIcon.Confirm: case ButtonIcon.Add: case ButtonIcon.Close:
                    g.FillEllipse(fill,.5f,.5f,15,15);
                    if(icon==ButtonIcon.Confirm) Check(g,ink,2.2f);
                    else using(var p=Stroke(ink,2)) {
                        if(icon==ButtonIcon.Close) { g.DrawLine(p,5,5,11,11); g.DrawLine(p,5,11,11,5); }
                        else { g.DrawLine(p,4,8,12,8); g.DrawLine(p,8,4,8,12); }
                    }
                    break;
                case ButtonIcon.Crosshair:
                    using(var p=Stroke(fill,1.9f)) {
                        g.DrawEllipse(p,2.2f,2.2f,11.6f,11.6f);
                        g.DrawLine(p,8,.95f,8,4.1f); g.DrawLine(p,8,11.9f,8,15.05f);
                        g.DrawLine(p,.95f,8,4.1f,8); g.DrawLine(p,11.9f,8,15.05f,8);
                    }
                    g.FillEllipse(light,6.45f,6.45f,3.1f,3.1f);
                    break;
                case ButtonIcon.Brightness:
                    g.FillEllipse(fill,4,4,8,8);
                    using(var p=Stroke(fill,1.8f)) {
                        for(int i=0;i<8;i++) {
                            double a=i*Math.PI/4;
                            float x=(float)Math.Cos(a),y=(float)Math.Sin(a);
                            g.DrawLine(p,8+5.8f*x,8+5.8f*y,8+7*x,8+7*y);
                        }
                    }
                    break;
                case ButtonIcon.Night:
                    using(var moon=new GraphicsPath()) {
                        moon.AddBezier(7,1,-2,2,-1,15,8,15);
                        moon.AddBezier(8,15,12,15,14,12.5f,15,10);
                        moon.AddBezier(15,10,9,12,4.5f,6,7,1);
                        g.FillPath(fill,moon);
                    }
                    Sparkle(g,fill,11.5f,4.5f,3.5f);
                    break;
                case ButtonIcon.Game:
                    using(var pad=new GraphicsPath()) {
                        pad.AddBezier(4,3,1,3,.25f,10,.25f,12);
                        pad.AddBezier(.25f,12,.25f,15,3,15,5.5f,11.5f);
                        pad.AddLine(5.5f,11.5f,10.5f,11.5f);
                        pad.AddBezier(10.5f,11.5f,13,15,15.75f,15,15.75f,12);
                        pad.AddBezier(15.75f,12,15.75f,10,15,3,12,3);
                        g.FillPath(fill,pad);
                    }
                    using(var p=Stroke(ink,1.65f)) { g.DrawLine(p,3,7.5f,7,7.5f); g.DrawLine(p,5,5.5f,5,9.5f); }
                    g.FillEllipse(ink,9,7.5f,2,2); g.FillEllipse(ink,11.5f,5,2,2);
                    break;
                case ButtonIcon.Equalizer:
                    for(int i=0;i<3;i++) {
                        int x=i==1?11:5, y=3+5*i;
                        Box(g,fill,1,y-1,14,2,1);
                        g.FillEllipse(fill,x-2.5f,y-2.5f,5,5);
                        g.FillEllipse(ink,x-1,y-1,2,2);
                    }
                    break;
                case ButtonIcon.List:
                    for(int y=2;y<15;y+=5) {
                        Box(g,fill,1,y-.5f,3,3,.8f);
                        Box(g,fill,5.5f,y,9.5f,2,1);
                    }
                    break;
                case ButtonIcon.Keyboard:
                    Box(g,fill,0,2,16,12,2);
                    for(int y=4;y<=7;y+=3)
                        for(int x=1;x<=13;x+=3) g.FillRectangle(ink,x+.25f,y,1.5f,1.5f);
                    Box(g,ink,4,10,8,2,.75f);
                    break;
                case ButtonIcon.Search:
                    using(var p=Stroke(fill,2.8f)) g.DrawLine(p,10.5f,10.5f,14,14);
                    g.FillEllipse(fill,.5f,.5f,12,12);
                    g.FillEllipse(ink,2.5f,2.5f,8,8);
                    Sparkle(g,light,6.5f,6.5f,3);
                    break;
                case ButtonIcon.Package:
                    g.FillPolygon(fill,new[]{new Point(1,4),new Point(8,0),new Point(15,4),new Point(15,12),new Point(8,16),new Point(1,12)});
                    using(var p=Stroke(ink,1.4f)) {
                        g.DrawLines(p,new[]{new Point(1,4),new Point(8,8),new Point(15,4)});
                        g.DrawLine(p,8,8,8,16); g.DrawLine(p,5,2,12,6);
                    }
                    break;
                case ButtonIcon.More:
                    for(int x=1;x<=11;x+=5) g.FillEllipse(fill,x,6,4,4);
                    break;
                case ButtonIcon.Edit:
                    g.FillPolygon(fill,new[]{new Point(1,15),new Point(2,10),new Point(9,3),new Point(13,7),new Point(6,14)});
                    g.FillPolygon(fill,new[]{new PointF(10,2),new PointF(12,0),new PointF(16,4),new PointF(14,6)});
                    break;
                case ButtonIcon.Delete:
                    Box(g,fill,3,5,10,10.5f,1.5f);
                    Box(g,fill,1.5f,2,13,2,1);
                    Box(g,fill,5.5f,.5f,5,2.5f,1);
                    Box(g,ink,5.5f,6.5f,1.5f,7,.7f); Box(g,ink,9,6.5f,1.5f,7,.7f);
                    break;
                case ButtonIcon.Copy:
                    Box(g,fill,1,.5f,10,12,1.5f);
                    Box(g,ink,3,2.5f,12,13,2);
                    Box(g,fill,4.5f,4,10.5f,11.5f,1.5f);
                    Box(g,ink,6.5f,7,6.5f,1.5f,.7f); Box(g,ink,6.5f,10.5f,4.5f,1.5f,.7f);
                    break;
                case ButtonIcon.Save:
                    Box(g,fill,1,1,14,14,1.5f);
                    g.FillRectangle(ink,4,1,7,5); g.FillRectangle(fill,8,1,2,4);
                    Box(g,ink,4,8,8,6,1);
                    break;
                case ButtonIcon.Browse:
                    Box(g,fill,.5f,2,6.5f,6,1);
                    Box(g,fill,.5f,4,15,10,1.4f);
                    g.FillRectangle(ink,.5f,5,15,1.5f);
                    break;
                case ButtonIcon.Calibration:
                    using(var palette=new GraphicsPath()) {
                        palette.AddBezier(8,.5f,3,.5f,.5f,4,.5f,8);
                        palette.AddBezier(.5f,8,.5f,13,4,15.5f,8,15.5f);
                        palette.AddBezier(8,15.5f,13,15.5f,6,10,12,10);
                        palette.AddBezier(12,10,18,10,16,.5f,8,.5f);
                        g.FillPath(fill,palette);
                    }
                    g.FillEllipse(ink,3,6,2.5f,2.5f); g.FillEllipse(ink,6,3,2.5f,2.5f);
                    g.FillEllipse(ink,10.5f,4,2.5f,2.5f); g.FillEllipse(ink,4,10,2.5f,2.5f);
                    break;
                case ButtonIcon.Location:
                    using(var pin=new GraphicsPath()) {
                        pin.AddArc(2,0,12,12,150,240);
                        pin.AddLine(pin.GetLastPoint(),new PointF(8,16));
                        g.FillPath(fill,pin);
                    }
                    g.FillEllipse(ink,5,3,6,6);
                    break;
            }
        }
    }
    public class DialogButton : Button {
        public bool Primary;
        public int StepGlyph;
        readonly ButtonIcon icon;
        bool hovering,pressed;
        public DialogButton() : this(ButtonIcon.None) { }
        internal DialogButton(ButtonIcon icon) {
            this.icon=icon;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
        }
        protected override void OnMouseEnter(EventArgs e) { hovering=true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovering=false; pressed=false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { pressed=true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed=false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnPaint(PaintEventArgs e) {
            bool tab=AccessibleRole==AccessibleRole.PageTab, contrast=SystemInformation.HighContrast;
            if(StepGlyph!=0 && !contrast) { DrawStep(e.Graphics); return; }
            Color foreground;
            if(tab) foreground=DrawTab(e.Graphics,contrast);
            else if(contrast) {
                if(icon==ButtonIcon.None) { base.OnPaint(e); return; }
                ControlPaint.DrawButton(e.Graphics,ClientRectangle,!Enabled?ButtonState.Inactive:pressed?ButtonState.Pushed:ButtonState.Normal);
                foreground=Enabled?SystemColors.ControlText:SystemColors.GrayText;
            } else {
                e.Graphics.Clear(Parent==null?DialogTheme.Background:Parent.BackColor); e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
                Color fill=Primary?DialogTheme.Accent:DialogTheme.Surface;
                if(!Enabled) fill=DialogTheme.Surface;
                else {
                    if(pressed) fill=ControlPaint.Dark(fill,.12f); else if(hovering) fill=ControlPaint.Light(fill,.12f);
                }
                using(var path=DialogTheme.ControlOutline(ClientSize,Font))
                using(var brush=new SolidBrush(fill)) using(var pen=new Pen(Focused?DialogTheme.Accent:DialogTheme.Border)) {
                    e.Graphics.FillPath(brush,path); if(!Primary || Focused) e.Graphics.DrawPath(pen,path);
                }
                foreground=!Enabled?DialogTheme.Muted:Primary?DialogTheme.Background:DialogTheme.Text;
            }
            if(icon!=ButtonIcon.None) DrawIconLabel(e.Graphics,foreground,tab,contrast);
            else TextRenderer.DrawText(e.Graphics,Text,Font,ClientRectangle,foreground,
                TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
            if(Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics,Rectangle.Inflate(ClientRectangle,-5,-5));
        }
        void DrawStep(Graphics g) {
            g.Clear(Parent==null?BackColor:Parent.BackColor);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.PixelOffsetMode=PixelOffsetMode.Half;
            bool time=Parent is BrightnessTimeInput;
            float scale=Font.Size/10f,x=Width/2f,y=Height/2f,arm=(time?5f:4.5f)*scale;
            Color ink=Enabled?DialogTheme.Text:DialogTheme.Muted;
            if(Enabled && (pressed || hovering || (Focused && ShowFocusCues))) {
                float height=Math.Min((time?32:26)*scale,Height-2*scale);
                var bounds=new RectangleF(2*scale,y-height/2,Width-4*scale,height);
                using(var path=DialogTheme.Round(bounds,5*scale))
                using(var fill=new SolidBrush(pressed?DialogTheme.Accent:Color.FromArgb(62,92,85))) g.FillPath(fill,path);
                ink=pressed?DialogTheme.Background:Color.FromArgb(222,255,244);
            }
            using(var pen=new Pen(ink,1.6f*scale) {StartCap=LineCap.Round,EndCap=LineCap.Round}) {
                g.DrawLine(pen,x-arm,y,x+arm,y);
                if(StepGlyph>0) g.DrawLine(pen,x,y-arm,x,y+arm);
            }
        }
        Color DrawTab(Graphics g,bool contrast) {
            Color page=Parent==null?BackColor:Parent.BackColor;
            Color fill=contrast?SystemColors.Control:ControlPaint.Dark(page,.16f);
            if(Primary) fill=page;
            else if(Enabled && hovering) fill=contrast?SystemColors.ControlLight:DialogTheme.Surface;
            g.Clear(fill);
            if(Primary) using(var accent=new SolidBrush(contrast?SystemColors.Highlight:DialogTheme.Accent))
                g.FillRectangle(accent,0,0,Width,Math.Max(2,(int)Math.Round(2*g.DpiY/96f)));
            if(contrast) return Enabled?SystemColors.ControlText:SystemColors.GrayText;
            return Enabled && (Primary || hovering)?DialogTheme.Text:DialogTheme.Muted;
        }
        void DrawIconLabel(Graphics g,Color color,bool tab,bool contrast) {
            const TextFormatFlags flags=TextFormatFlags.SingleLine|TextFormatFlags.NoPadding|TextFormatFlags.VerticalCenter;
            var labelFlags=flags|(ShowKeyboardCues?TextFormatFlags.Default:TextFormatFlags.HidePrefix);
            int side=(int)Math.Round(Font.SizeInPoints*1.2f*g.DpiX/72f);
            int gap=(int)Math.Round(side*.4f);
            int available=Width-side-3*gap;
            if(available<=0) return;
            int textWidth=Math.Min(available,TextRenderer.MeasureText(g,Text,Font,Size.Empty,labelFlags).Width);
            int left=(Width-side-gap-textWidth)/2;
            bool primary=Primary && !tab && Enabled && !contrast;
            UiIcons.Draw(g,icon,left,(Height-side)/2,side,
                primary || !Enabled || contrast?color:Color.Empty,primary?DialogTheme.Accent:BackColor,dialogButton:true);
            TextRenderer.DrawText(g,Text,Font,new Rectangle(left+side+gap,0,textWidth,Height),color,
                labelFlags|TextFormatFlags.EndEllipsis);
        }
    }
    public sealed class DialogTabs : Panel {
        internal sealed class Page : Panel {
            internal readonly ButtonIcon Icon;
            internal Page(string text,ButtonIcon icon) { Text=text; Icon=icon; }
        }
        public sealed class Pages : System.Collections.ObjectModel.Collection<Panel> {
            readonly DialogTabs owner;
            internal Pages(DialogTabs owner) { this.owner=owner; }
            protected override void InsertItem(int index,Panel page) { base.InsertItem(index,page); owner.AddPage(page); }
            public void AddRange(Panel[] pages) { foreach(var page in pages) Add(page); }
        }
        public readonly Pages TabPages;
        sealed class TabButton : DialogButton {
            internal TabButton(ButtonIcon icon) : base(icon) { }
            internal void SetSelected(bool selected) {
                Primary=selected;
                Cursor=selected?Cursors.Default:Cursors.Hand;
                Invalidate();
            }
            protected override void WndProc(ref Message m) {
                // Let the strip receive mouse input over the current tab while keeping keyboard focus.
                if(Primary && m.Msg==0x0084) { m.Result=new IntPtr(-1); return; } // WM_NCHITTEST, HTTRANSPARENT
                base.WndProc(ref m);
            }
            protected override void OnClick(EventArgs e) { if(!Primary) base.OnClick(e); }
        }
        readonly System.Collections.Generic.List<TabButton> buttons=new System.Collections.Generic.List<TabButton>();
        int selected=-1;
        internal event Action SelectedIndexChanging;
        public event EventHandler SelectedIndexChanged;
        readonly bool redrawStrip;
        public DialogTabs() : this(false) { }
        internal DialogTabs(bool redrawStrip) {
            this.redrawStrip=redrawStrip;
            TabPages=new Pages(this); AccessibleRole=AccessibleRole.PageTabList;
        }
        // Composite the child windows only while swapping game tabs. Keeping this
        // style on during wheel input also buffers every list repaint at the parent.
        bool swappingPages;
        protected override CreateParams CreateParams {
            get {
                var parameters=base.CreateParams;
                if(swappingPages) parameters.ExStyle|=0x02000000; // WS_EX_COMPOSITED
                return parameters;
            }
        }
        public int SelectedIndex {
            get { return selected; }
            set {
                if(value<0 || value>=TabPages.Count || value==selected) return;
                if(!IsHandleCreated || !Visible) { SelectPage(value); return; }
                var window=TopLevelControl as DialogForm;
                if(!redrawStrip && window!=null && window.IsHandleCreated) {
                    // The settings footer changes with the page, so paint both together.
                    window.PaintTabChange(delegate { SelectPage(value); });
                    return;
                }
                try {
                    swappingPages=true; UpdateStyles();
                    SelectPage(value);
                    if(IsHandleCreated && Visible) DialogForm.RedrawWindow(Handle,IntPtr.Zero,IntPtr.Zero,0x0185);
                } finally { swappingPages=false; if(IsHandleCreated) UpdateStyles(); }
            }
        }
        void SelectPage(int index) {
            int previous=selected;
            if(SelectedIndexChanging!=null) SelectedIndexChanging();
            SuspendLayout();
            try {
                selected=index;
                TabPages[index].Visible=true;
                TabPages[index].BringToFront();
                if(previous>=0) {
                    TabPages[previous].Visible=false;
                    buttons[previous].SetSelected(false);
                }
                buttons[index].SetSelected(true);
            } finally { ResumeLayout(true); }
            if(SelectedIndexChanged!=null) SelectedIndexChanged(this,EventArgs.Empty);
        }
        void AddPage(Panel page) {
            int index=buttons.Count;
            var tab=page as Page;
            var button=new TabButton(tab==null?ButtonIcon.None:tab.Icon) {Text=page.Text,AccessibleRole=AccessibleRole.PageTab,TabIndex=index};
            button.SetSelected(false);
            button.Click+=delegate { SelectedIndex=index; };
            page.TextChanged+=delegate { button.Text=page.Text; };
            buttons.Add(button); Controls.Add(button); page.Visible=false; Controls.Add(page);
            if(selected<0) SelectedIndex=0;
            LayoutPages();
        }
        void LayoutPages() {
            if(buttons==null || buttons.Count==0) return;
            int header=(int)(42*Font.Size/10f);
            int left=0;
            for(int i=0;i<buttons.Count;i++) {
                int right=ClientSize.Width*(i+1)/buttons.Count;
                buttons[i].SetBounds(left,0,right-left,header);
                TabPages[i].SetBounds(0,header,ClientSize.Width,Math.Max(0,ClientSize.Height-header));
                left=right;
            }
        }
        protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); LayoutPages(); }
        protected override bool ProcessCmdKey(ref Message msg,Keys keyData) {
            if(keyData==(Keys.Control|Keys.Tab) || keyData==(Keys.Control|Keys.Shift|Keys.Tab)) {
                SelectedIndex=(SelectedIndex+((keyData&Keys.Shift)!=0?TabPages.Count-1:1))%TabPages.Count; buttons[SelectedIndex].Focus(); return true;
            }
            return base.ProcessCmdKey(ref msg,keyData);
        }
    }
    public sealed class GameListsForm : DialogForm {
        protected override CreateParams CreateParams {
            get {
                var parameters=base.CreateParams;
                // Each list buffers its own painting. Compositing the entire
                // native child tree adds latency when a tab becomes visible.
                parameters.ExStyle&=~0x02000000; // WS_EX_COMPOSITED
                return parameters;
            }
        }
        // ListViewItem.Checked queries the native item at its last virtual index.
        // Keep the rule state with the executable while a sort rearranges indices.
        internal sealed class GameRow {
            public readonly string Executable,Status,Detected;
            public readonly bool Enabled,CanRemove;
            ListViewItem item;
            public GameRow(string executable,string status,string detected,bool enabled,bool canRemove) {
                Executable=executable??""; Status=status??""; Detected=detected??"";
                Enabled=enabled; CanRemove=canRemove;
            }
            public ListViewItem Item { get {
                if(item==null) item=new ListViewItem(new[]{"",Executable,Status,Detected,"\u2022\u2022\u2022"}) { Checked=Enabled };
                return item;
            } }
            public string ColumnText(int column) {
                if(column==GameListView.ExecutableColumn) return Executable;
                if(column==GameListView.DetectedColumn) return Detected;
                return Status;
            }
            public GameRow WithEnabled(bool value) {
                return new GameRow(Executable,Status,Detected,value,CanRemove);
            }
        }
        internal sealed class GameListView : DialogListView {
            [StructLayout(LayoutKind.Sequential)]
            struct ItemRect { public int Left,Top,Right,Bottom; }
            [DllImport("user32.dll",EntryPoint="SendMessageW")] static extern IntPtr GetItemRectangle(IntPtr window,int message,IntPtr index,ref ItemRect rect);
            // ColumnClick supplies only a column index. Keep the native header's
            // mouse-down target until it finishes dispatching the click.
            sealed class HeaderInput : NativeWindow {
                readonly GameListView list;
                public bool OnCheck;
                public HeaderInput(GameListView list) { this.list=list; }
                protected override void WndProc(ref Message m) {
                    if(m.Msg==0x201 || m.Msg==0x203) {
                        int x=(short)m.LParam.ToInt64();
                        // The right inset is the separate sort target, even when the arrow is hidden.
                        OnCheck=x>=0 && x<list.Columns[0].Width-list.Inset;
                    }
                    base.WndProc(ref m);
                    if(m.Msg==0x202) OnCheck=false;
                }
            }
            internal System.Collections.Generic.List<GameRow> Games;
            GameListAutomation automation;
            internal int RowsPerViewport { get { return SendMessage(Handle,0x1028 /* LVM_GETCOUNTPERPAGE */,IntPtr.Zero,IntPtr.Zero).ToInt32(); } }
            internal void ActivateGame() { OnItemActivate(EventArgs.Empty); }
            [DllImport("UIAutomationCore.dll")]
            static extern IntPtr UiaReturnRawElementProvider(IntPtr hwnd,IntPtr wparam,IntPtr lparam,IntPtr provider);
            HeaderInput header;
            protected override void OnHandleCreated(EventArgs e) {
                base.OnHandleCreated(e);
                header=new HeaderInput(this);
                header.AssignHandle(SendMessage(Handle,0x101f /* LVM_GETHEADER */,IntPtr.Zero,IntPtr.Zero));
                // Otherwise the native resize grip intercepts clicks on the checkbox sort arrow.
                const int style=-16,noSizing=0x0800; // GWL_STYLE, HDS_NOSIZING
                DialogForm.SetWindowLong(header.Handle,style,DialogForm.GetWindowLong(header.Handle,style)|noSizing);
                if(Parent!=null) Parent.PerformLayout();
            }
            protected override void OnHandleDestroyed(EventArgs e) {
                if(automation!=null) {
                    UiaReturnRawElementProvider(Handle,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
                    automation=null;
                }
                if(header!=null && header.Handle!=IntPtr.Zero) header.ReleaseHandle();
                header=null;
                base.OnHandleDestroyed(e);
            }
            [StructLayout(LayoutKind.Sequential)]
            struct NotifyHeader { public IntPtr Window,Id; public int Code; }
            [StructLayout(LayoutKind.Sequential)]
            struct CustomDraw {
                public NotifyHeader Header;
                public int Stage;
                public IntPtr DC;
                public int Left,Top,Right,Bottom;
                public IntPtr Item;
            }
            // WinForms' Details painter looks up a virtual item several times per
            // cell. Paint its columns together at CDDS_ITEMPREPAINT.
            bool DrawGameRow(ref Message message) {
                if(Marshal.ReadInt32(message.LParam,2*IntPtr.Size)!=-12 /* NM_CUSTOMDRAW */) return false;
                var draw=(CustomDraw)Marshal.PtrToStructure(message.LParam,typeof(CustomDraw));
                if(draw.Stage==1 /* CDDS_PREPAINT */) {
                    base.WndProc(ref message);
                    message.Result=(IntPtr)(message.Result.ToInt64()|0x10 /* CDRF_NOTIFYPOSTPAINT */);
                    return true;
                }
                if(draw.Stage==2 /* CDDS_POSTPAINT */ && VirtualListSize>0) {
                    // End the table at its last row and blend the unused area into the page.
                    int top=GetItemRect(VirtualListSize-1).Bottom;
                    if(top<ClientSize.Height) {
                        using(var graphics=Graphics.FromHdc(draw.DC))
                        using(var brush=new SolidBrush(DialogTheme.Background))
                            graphics.FillRectangle(brush,0,top,ClientSize.Width,ClientSize.Height-top);
                    }
                    message.Result=IntPtr.Zero;
                    return true;
                }
                if(draw.Stage!=0x10001 /* CDDS_ITEMPREPAINT */) return false;
                int index=draw.Item.ToInt32();
                if(index<0 || index>=VirtualListSize) return false;
                var item=Items[index];
                bool selected=item.Selected;
                var row=Rectangle.FromLTRB(draw.Left,draw.Top,draw.Right,draw.Bottom);
                using(var graphics=Graphics.FromHdc(draw.DC))
                using(var divider=new Pen(DialogTheme.Border))
                using(var brush=new SolidBrush(selected?DialogTheme.Selection:DialogTheme.Surface)) {
                    graphics.FillRectangle(brush,row);
                    var cell=row;
                    for(int column=0;column<Columns.Count;column++) {
                        cell.Width=Columns[column].Width;
                        if(column==0) DrawColumnCheck(graphics,cell,item.Checked?CheckState.Checked:CheckState.Unchecked,Enabled);
                        else if(column==ActionsColumn) DrawActions(graphics,cell,index,selected);
                        else DrawColumnText(graphics,item.SubItems[column].Text,cell,DialogTheme.Muted);
                        if(column<ActionsColumn) DrawColumnDivider(graphics,divider,cell);
                        cell.X+=cell.Width;
                    }
                    graphics.DrawLine(divider,row.Left,row.Bottom-1,cell.X-1,row.Bottom-1);
                }
                message.Result=(IntPtr)4; // CDRF_SKIPDEFAULT
                return true;
            }
            public Action<ListViewItem> Toggle;
            internal override bool CanDelete(int index) { return Games[index].CanRemove; }
            internal const int ExecutableColumn=1, DetectedColumn=3, ActionsColumn=4;
            public Action ToggleAll;
            public Action<bool> SortRows;
            CheckState headerState;
            public bool SortedByEnabled { get { return SortColumn==0; } }
            public void SetHeaderState(CheckState state) {
                headerState=state;
                string title=DialogTheme.CheckMark(state);
                Columns[0].Tag=title;
                Columns[0].Text=title+(SortedByEnabled?SortArrow:"");
            }
            static void DrawColumnDivider(Graphics graphics,Pen pen,Rectangle cell) {
                graphics.DrawLine(pen,cell.Right-2,cell.Top,cell.Right-2,cell.Bottom-1);
            }
            internal void DrawHeader(DrawListViewColumnHeaderEventArgs e) {
                var cell=e.Bounds;
                var graphics=e.Graphics;
                bool contrast=SystemInformation.HighContrast;
                Color ink=contrast?SystemColors.ControlText:DialogTheme.Muted;
                using(var fill=new SolidBrush(contrast?SystemColors.Control:DialogTheme.Surface)) graphics.FillRectangle(fill,cell);
                using(var divider=new Pen(contrast?SystemColors.ControlDark:DialogTheme.Border)) {
                    if(e.ColumnIndex<ActionsColumn) DrawColumnDivider(graphics,divider,cell);
                    graphics.DrawLine(divider,cell.Left,cell.Bottom-1,cell.Right-1,cell.Bottom-1);
                }
                int inset=Inset;
                var label=Rectangle.Inflate(cell,-inset,0);
                bool sorted=e.ColumnIndex==SortColumn;
                string title=sorted?(string)e.Header.Tag:e.Header.Text;
                if(e.ColumnIndex==0) DrawColumnCheck(graphics,cell,headerState,VirtualListSize>0);
                if(sorted) {
                    int half=e.ColumnIndex==0?inset/3:inset/2, height=half+1;
                    int right=cell.Right-(e.ColumnIndex==0?3:inset+1), top=cell.Top+(cell.Height-height)/2;
                    int baseY=Descending?top:top+height;
                    using(var fill=new SolidBrush(ink)) graphics.FillPolygon(fill,new[]{
                        new Point(right-2*half,baseY),new Point(right,baseY),
                        new Point(right-half,Descending?top+height:top)});
                    label.Width=Math.Max(0,right-2*half-4-label.Left);
                }
                var flags=DialogTheme.ColumnText;
                if(e.Header.TextAlign==HorizontalAlignment.Center) flags|=TextFormatFlags.HorizontalCenter;
                if(e.ColumnIndex!=0 && label.Width>0) TextRenderer.DrawText(graphics,title,Font,label,ink,flags);
            }
            protected override void OnColumnClick(ColumnClickEventArgs e) {
                CommitSingleClick();
                if(e.Column==0 && header!=null && header.OnCheck) {
                    if(ToggleAll!=null) ToggleAll();
                    return;
                }
                base.OnColumnClick(e);
            }
            protected override bool CanSortColumn(int column) { return column>=0 && column<=DetectedColumn; }
            protected override void ApplyColumnSort() {
                SortRows(false);
                if(settingsKey==null) return;
                try {
                    Registry.SetValue(settingsKey,sortValue,new[]{Columns[SortColumn].Name,Descending?"Descending":"Ascending"},RegistryValueKind.MultiString);
                } catch(UnauthorizedAccessException) { } catch(System.Security.SecurityException) { } catch(System.IO.IOException) { }
            }
            void RestoreSort() {
                string[] saved=null;
                if(settingsKey!=null) {
                    try { saved=Registry.GetValue(settingsKey,sortValue,null) as string[]; }
                    catch(UnauthorizedAccessException) { } catch(System.Security.SecurityException) { } catch(System.IO.IOException) { }
                }
                if(saved!=null && saved.Length==2 && (saved[1]=="Ascending" || saved[1]=="Descending")) {
                    int column=Columns.IndexOfKey(saved[0]);
                    if(CanSortColumn(column)) {
                        SelectSortColumn(column,saved[1]=="Descending");
                        return;
                    }
                }
                SelectSortColumn(ExecutableColumn,false);
            }
            public void SortGames(System.Collections.Generic.List<GameRow> games) {
                if(SortColumn<0) return;
                games.Sort(delegate(GameRow a,GameRow b) {
                    string left=a.ColumnText(SortColumn),right=b.ColumnText(SortColumn);
                    int order;
                    if(SortedByEnabled) order=b.Enabled.CompareTo(a.Enabled);
                    else if(SortColumn==DetectedColumn) {
                        DateTime x,y;
                        DateTime.TryParse(left,out x); DateTime.TryParse(right,out y);
                        order=x.CompareTo(y);
                    } else order=StringComparer.OrdinalIgnoreCase.Compare(left,right);
                    if(order==0) order=StringComparer.OrdinalIgnoreCase.Compare(a.Executable,b.Executable);
                    return Descending ? -order : order;
                });
            }
            public Action<ListViewItem,Point,bool> OpenMenu;
            readonly System.Windows.Forms.Timer singleClickTimer=new System.Windows.Forms.Timer();
            ListViewItem pendingCheck;
            readonly string settingsKey,sortValue;
            public GameListView(string settingsKey,string section) {
                this.settingsKey=settingsKey;
                // Keep the saved sort order from before the Installed tab was renamed.
                sortValue="GameListSort."+(section=="Installed" ? "Defaults" : section);
                VirtualMode=true; CheckBoxes=true;
                Columns.Add("Enabled",""); Columns.Add("Executable","Executable"); Columns.Add("Status","Status"); Columns.Add("Detected","First detected");
                Columns.Add("Actions",48,HorizontalAlignment.Center);
                RestoreSort();
                if(SystemInformation.HighContrast) {
                    OwnerDraw=true;
                    DrawColumnHeader+=delegate(object sender,DrawListViewColumnHeaderEventArgs e) { DrawHeader(e); };
                }
                singleClickTimer.Tick+=delegate { CommitSingleClick(); };
            }
            public void CommitSingleClick() {
                singleClickTimer.Stop();
                var item=pendingCheck;
                pendingCheck=null;
                if(item!=null && Toggle!=null) Toggle(item);
            }
            internal override void InvokeAction(ButtonIcon icon) {
                if(icon!=ButtonIcon.More) { base.InvokeAction(icon); return; }
                if(SelectedIndices.Count!=1) return;
                var item=Items[SelectedIndices[0]];
                OpenMenu(item,new Point(ActionLeft+ActionCount*ActionWidth,item.Bounds.Bottom),true);
            }
            protected override void OnLeave(EventArgs e) {
                CommitSingleClick();
                base.OnLeave(e);
            }
            protected override void Dispose(bool disposing) {
                if(disposing) singleClickTimer.Dispose();
                base.Dispose(disposing);
            }
            // Native virtual lists expose the stored check state, but do not own it.
            // Request the change against the clicked executable on the tray thread.
            protected override void WndProc(ref Message m) {
                if(m.Msg==0x003d /* WM_GETOBJECT */ && unchecked((int)m.LParam.ToInt64())==System.Windows.Automation.Provider.AutomationInteropProvider.RootObjectId) {
                    if(automation==null) automation=new GameListAutomation(this);
                    m.Result=System.Windows.Automation.Provider.AutomationInteropProvider.ReturnRawElementProvider(Handle,m.WParam,m.LParam,automation);
                    return;
                }
                if(m.Msg==0x204e /* reflected WM_NOTIFY */ && OwnerDraw && !SystemInformation.HighContrast && DrawGameRow(ref m)) return;
                if(m.Msg==0x0201 || m.Msg==0x0203 || m.Msg==0x007b) { // left down/double-click, context menu
                    int point=unchecked((int)m.LParam.ToInt64());
                    Point p=new Point((short)point,(short)(point>>16));
                    if(m.Msg==0x007b) {
                        CommitSingleClick();
                        Point local=PointToClient(p);
                        var item=point==-1 ? FocusedItem : ClientRectangle.Contains(local) ? HitTest(local).Item : null;
                        if(item!=null && OpenMenu!=null) {
                            item.Selected=item.Focused=true;
                            OpenMenu(item,point==-1 ? new Point(12,item.Bounds.Bottom) : local,false);
                        }
                        return;
                    }
                    var hit=HitTest(p);
                    if(hit.Item!=null && hit.SubItem==hit.Item.SubItems[ActionsColumn]) {
                        CommitSingleClick();
                        base.WndProc(ref m);
                        return;
                    }
                    bool onCheck=hit.Item!=null && p.X>=0 && p.X<Columns[0].Width;
                    if(m.Msg==0x0203) {
                        singleClickTimer.Stop();
                        pendingCheck=null;
                        if(hit.Item!=null && !onCheck) {
                            hit.Item.Selected=hit.Item.Focused=true;
                            OnItemActivate(EventArgs.Empty);
                        }
                        return;
                    }
                    CommitSingleClick();
                    if(hit.Item!=null && onCheck) {
                        Focus();
                        hit.Item.Selected=hit.Item.Focused=true;
                        // The first press of a double-click is an ordinary mouse down.
                        // Wait until Windows has distinguished the two before saving.
                        pendingCheck=hit.Item;
                        singleClickTimer.Interval=SystemInformation.DoubleClickTime;
                        singleClickTimer.Start();
                        return;
                    }
                }
                base.WndProc(ref m);
                // Wheel, scrollbar, keyboard, EnsureVisible, programmatic scroll and resize can move the viewport.
                if(automation!=null && (m.Msg==0x0115 || m.Msg==0x020a || m.Msg==0x0100 || m.Msg==0x1013 || m.Msg==0x1014 || m.Msg==0x0005))
                    automation.ViewChanged(false);
            }
            internal void AutomationRowsChanged() { if(automation!=null) automation.ViewChanged(true); }
            protected override void OnSelectedIndexChanged(EventArgs e) {
                base.OnSelectedIndexChanged(e);
                if(automation!=null) automation.SelectionChanged();
            }
            protected override void OnKeyDown(KeyEventArgs e) {
                CommitSingleClick();
                if(e.KeyData==Keys.Space && SelectedIndices.Count==1) {
                    e.SuppressKeyPress=true;
                    if(Toggle!=null) Toggle(Items[SelectedIndices[0]]);
                } else base.OnKeyDown(e);
            }
            protected override void SetBoundsCore(int x,int y,int width,int height,BoundsSpecified specified) {
                if(IsHandleCreated && VirtualListSize>0) {
                    // Dock to whole rows so the scrollbar ends level with the final game.
                    var first=new ItemRect();
                    if(GetItemRectangle(Handle,0x100e /* LVM_GETITEMRECT */,IntPtr.Zero,ref first)!=IntPtr.Zero) {
                        int rowHeight=first.Bottom-first.Top;
                        if(rowHeight>0 && height>=2*rowHeight && height>=first.Top)
                            height-=(height-first.Top)%rowHeight;
                    }
                }
                // Paint the resized list only after FitColumns has adjusted all five columns.
                bool batch=IsHandleCreated && Visible && VirtualListSize>0 && width!=Width;
                if(batch) BeginUpdate();
                try { base.SetBoundsCore(x,y,width,height,specified); }
                finally { if(batch) EndUpdate(); }
            }
            internal override void FitColumns() {
                if(Columns.Count!=5) return;
                // Let More fill the unused scrollbar space so the other columns stay aligned across tabs.
                int border=BorderStyle==BorderStyle.Fixed3D ? SystemInformation.Border3DSize.Width*2 : 0;
                int available=ClientSize.Width;
                int scrollbar=Math.Max(0,Width-available-border);
                int actions=Math.Min(available,3*ActionWidth+Math.Max(0,SystemInformation.VerticalScrollBarWidth-scrollbar));
                int check=Math.Min(available-actions,CheckSize+1+2*Inset);
                int width=available-actions-check;
                int executable=width*44/100, status=width*34/100;
                if(Columns[0].Width!=check) Columns[0].Width=check;
                if(Columns[ExecutableColumn].Width!=executable) Columns[ExecutableColumn].Width=executable;
                if(Columns[2].Width!=status) Columns[2].Width=status;
                if(Columns[DetectedColumn].Width!=width-executable-status) Columns[DetectedColumn].Width=width-executable-status;
                if(Columns[ActionsColumn].Width!=actions) Columns[ActionsColumn].Width=actions;
                base.FitColumns();
            }
            protected override void OnColumnWidthChanging(ColumnWidthChangingEventArgs e) {
                base.OnColumnWidthChanging(e);
                e.NewWidth=Columns[e.ColumnIndex].Width;
                e.Cancel=true;
            }
        }
        public readonly Button RefreshButton = new DialogButton(ButtonIcon.Refresh);
        public readonly ToolStripMenuItem RemoveButton=new ToolStripMenuItem("Remove game");
        public event Action<string[],bool> EnableRequested;
        internal bool AllowToggle=true;
        public bool CanRemoveSelected { get {
            int i=tabs.SelectedIndex;
            return !String.IsNullOrEmpty(SelectedExecutable) && rows[i][lists[i].SelectedIndices[0]].CanRemove;
        } }
        public readonly Button UpdateCommunityButton = new DialogButton(ButtonIcon.Update) {Text="Update community list"};
        internal readonly SaveStatusLabel CommunityUpdateStatus;
        public readonly CheckBox UseCommunityApps = new DialogCheckBox { Text="Use community app list" };
        public readonly Button AddRunningButton = new DialogButton(ButtonIcon.Crosshair), AddGameButton = new DialogButton(ButtonIcon.Add);
        public readonly ToolStripMenuItem EditRuleButton=new ToolStripMenuItem("Game settings"), LaunchButton=new ToolStripMenuItem("Launch with HDR"), ShortcutButton=new ToolStripMenuItem("Create shortcut");
        public string SelectedExecutable { get {
            int index=tabs.SelectedIndex;
            if(index<0 || index>=lists.Length || lists[index]==null) return "";
            var selected=lists[index].SelectedIndices;
            if(selected.Count!=1) return "";
            int row=selected[0];
            return row<rows[index].Count ? rows[index][row].Executable : "";
        } }
        readonly DialogTabs tabs = new DialogTabs(true);
        readonly string[] sections = { "Auto-detected", "Installed", "Custom" };
        readonly int[] enabledCounts = new int[3];
        readonly GameListView[] lists = new GameListView[3];
        readonly string[] savedSelection=new string[3];
        readonly int[] savedTop=new int[3];
        readonly ContextMenuStrip itemMenu=new ContextMenuStrip();
        readonly System.Collections.Generic.List<GameRow>[] rows = new System.Collections.Generic.List<GameRow>[3];
        readonly Label[] emptyStates = new Label[3];
        public GameListsForm() : this(null,null) { }
        internal GameListsForm(Panel footer,string settingsKey) {
            Text="Game lists"; Font=new Font("Segoe UI",10);
            AutoScaleDimensions=new SizeF(96,96); AutoScaleMode=AutoScaleMode.Dpi;
            ClientSize=new Size(880,footer==null?660:660-SettingsFooterHeight); MinimumSize=footer==null?new Size(896,699):Size.Empty;
            StartPosition=FormStartPosition.CenterScreen;
            var descriptions=new[]{
                "Choose which games turn on HDR automatically and see when each was first detected.",
                "See which games on this PC match the community list. Choose Refresh to scan again.",
                "Add games manually and manage exclusions. Double-click a game to edit its HDR settings."
            };
            var caption=DialogTheme.AddSettingsHeader(this,Text,descriptions[0]);
            itemMenu.Renderer=new TrayMenuRenderer(); itemMenu.ShowImageMargin=false;
            itemMenu.Font=Font; itemMenu.MinimumSize=new Size(180,0);
            TrayMenuTheme.ApplyCorners(itemMenu);
            var toggle=itemMenu.Items.Add("Disable game");
            itemMenu.Items.AddRange(new ToolStripItem[]{new ToolStripSeparator(),LaunchButton,ShortcutButton});
            toggle.Click+=delegate {
                var list=lists[tabs.SelectedIndex];
                if(list.SelectedIndices.Count==1) list.Toggle(list.Items[list.SelectedIndices[0]]);
            };
            Disposed+=delegate {itemMenu.Dispose(); EditRuleButton.Dispose(); RemoveButton.Dispose();};
            tabs.SetBounds(0,122,ClientSize.Width,660-SettingsFooterHeight-122);
            tabs.Anchor=AnchorStyles.Top|AnchorStyles.Bottom|AnchorStyles.Left|AnchorStyles.Right;
            var sectionIcons=new[]{ButtonIcon.Search,ButtonIcon.Package,ButtonIcon.Edit};
            for (int i=0;i<sections.Length;i++) {
                var page=new DialogTabs.Page(sections[i],sectionIcons[i]);
                int section=i;
                rows[i]=new System.Collections.Generic.List<GameRow>();
                var list=new GameListView(settingsKey,sections[i]) { Dock=DockStyle.Fill, View=View.Details,
                    FullRowSelect=true, HideSelection=false, MultiSelect=false, AccessibleName=sections[i]+" games" };
                // Hidden tabs otherwise insert every native item on their first
                // handle creation. Virtual lists request only the visible rows.
                list.Games=rows[i];
                list.RetrieveVirtualItem+=delegate(object sender,RetrieveVirtualItemEventArgs e) { e.Item=rows[section][e.ItemIndex].Item; };
                list.SearchForVirtualItem+=delegate(object sender,SearchForVirtualItemEventArgs e) {
                    if(!e.IsTextSearch || rows[section].Count==0) return;
                    int count=rows[section].Count, start=Math.Max(0,e.StartIndex)%count;
                    for(int offset=0;offset<count;offset++) {
                        int index=(start+offset)%count;
                        var item=rows[section][index];
                        int columns=e.IncludeSubItemsInSearch ? GameListView.ActionsColumn : GameListView.ExecutableColumn+1;
                        for(int column=GameListView.ExecutableColumn;column<columns;column++) {
                            string text=item.ColumnText(column);
                            if(e.IsPrefixSearch ? text.StartsWith(e.Text,StringComparison.OrdinalIgnoreCase) : String.Equals(text,e.Text,StringComparison.OrdinalIgnoreCase)) {
                                e.Index=index; return;
                            }
                        }
                    }
                };
                list.AccessibleDescription="The first header checkbox toggles all games in this tab. Click just to its right to sort by check state. Select a game and press Shift+F10 to open its actions.";
                list.Toggle=delegate(ListViewItem item) {
                    if(!AllowToggle || EnableRequested==null) return;
                    // A refresh can replace the virtual items during the double-click interval.
                    int at=FindExecutable(section,ExecutableOf(item));
                    if(at<0) return;
                    var row=rows[section][at];
                    var updated=row.WithEnabled(!row.Enabled);
                    rows[section][at]=updated;
                    enabledCounts[section]+=updated.Enabled ? 1 : -1;
                    UpdateSectionCaption(section);
                    if(list.SortedByEnabled) list.SortRows(true);
                    else list.RedrawItems(at,at,false);
                    EnableRequested(new[]{updated.Executable},updated.Enabled);
                };
                list.ToggleAll=delegate {
                    if(!AllowToggle || EnableRequested==null || rows[section].Count==0) return;
                    bool enable=enabledCounts[section]!=rows[section].Count;
                    var changed=new System.Collections.Generic.List<string>();
                    for(int at=0;at<rows[section].Count;at++) {
                        var item=rows[section][at];
                        if(item.Enabled==enable) continue;
                        var updated=item.WithEnabled(enable);
                        rows[section][at]=updated;
                        changed.Add(updated.Executable);
                    }
                    enabledCounts[section]=enable?rows[section].Count:0;
                    UpdateSectionCaption(section);
                    if(list.SortedByEnabled) list.SortRows(true);
                    list.Invalidate();
                    EnableRequested(changed.ToArray(),enable);
                };
                list.SortRows=delegate(bool followSelection) {
                    string selected=SelectedExecutable;
                    list.BeginUpdate();
                    try {
                        list.SelectedIndices.Clear();
                        list.SortGames(rows[section]);
                        RestoreSelection(section,selected,followSelection);
                    } finally { list.EndUpdate(); }
                    list.AutomationRowsChanged();
                    if(!followSelection && list.VirtualListSize>0) list.TopItem=list.Items[0];
                    UpdateActions();
                };
                list.OpenMenu=delegate(ListViewItem item,Point position,bool fromDots) {
                    toggle.Text=item.Checked?"Disable game":"Enable game";
                    toggle.Enabled=AllowToggle;
                    if(fromDots) itemMenu.Show(list,position,ToolStripDropDownDirection.BelowLeft);
                    else itemMenu.Show(list,position);
                };
                list.ItemActivate+=delegate { if(EditRuleButton.Enabled) EditRuleButton.PerformClick(); };
                list.SetListActions(AddGameButton,EditRuleButton,RemoveButton,canAdd:i==2);
                lists[i]=list; page.Controls.Add(list); tabs.TabPages.Add(page);
                string[] hints={"No games detected yet.\r\nKnown games appear here while auto-enable HDR is on.","No community games to show.\r\nUpdate the community list to check for games.","Your custom list is empty.\r\nChoose Add game or Add running game to get started."};
                var empty=new Label {Text=hints[i],TextAlign=ContentAlignment.MiddleCenter,Dock=DockStyle.Fill,Tag="muted"};
                emptyStates[i]=empty;
                if(i==2) {
                    empty.Dock=DockStyle.None;
                    empty.Bounds=new Rectangle(0,list.Font.Height*2,list.Width,list.Height-list.Font.Height*2);
                    empty.Anchor=AnchorStyles.Top|AnchorStyles.Bottom|AnchorStyles.Left|AnchorStyles.Right;
                    list.Controls.Add(empty);
                } else page.Controls.Add(empty);
            }
            RefreshButton.Text="Refresh"; RefreshButton.SetBounds(0,74,100,38);
            UseCommunityApps.SetBounds(RefreshButton.Right+16,74,220,38);
            AddRunningButton.Text="Add running game"; AddRunningButton.SetBounds(ClientSize.Width-170,74,170,38);
            AddGameButton.Text="Add game"; AddGameButton.SetBounds(AddRunningButton.Left-140,74,130,38);
            if(footer==null) footer=CreateSettingsFooter();
            CommunityUpdateStatus=AddFooterAction(footer,UpdateCommunityButton,"CommunityUpdateStatus");
            RefreshButton.Anchor=AnchorStyles.Top|AnchorStyles.Left;
            AddRunningButton.Anchor=AddGameButton.Anchor=AnchorStyles.Top|AnchorStyles.Right;
            Controls.AddRange(new Control[] {RefreshButton,UseCommunityApps,AddGameButton,AddRunningButton,tabs});
            foreach(var list in lists) list.SelectedIndexChanged+=delegate { UpdateActions(); };
            tabs.SelectedIndexChanged+=delegate {
                caption.Text=descriptions[tabs.SelectedIndex];
                UpdateActions();
            };
            DialogTheme.Apply(this);
            FormClosing+=delegate { CommitPendingClicks(); };
            FinishRows();
        }
        internal void CommitPendingClicks() { foreach(var list in lists) list.CommitSingleClick(); }
        void UpdateActions() {
            AddGameButton.Visible=lists[tabs.SelectedIndex].CanAdd;
            EditRuleButton.Enabled=LaunchButton.Enabled=ShortcutButton.Enabled=!String.IsNullOrEmpty(SelectedExecutable);
            RemoveButton.Enabled=CanRemoveSelected;
        }
        public void ClearRows() {
            itemMenu.Close();
            for(int i=0;i<lists.Length;i++) {
                var indices=lists[i].SelectedIndices;
                savedSelection[i]=indices.Count==1 ? rows[i][indices[0]].Executable : null;
                savedTop[i]=lists[i].IsHandleCreated && rows[i].Count>0 && lists[i].TopItem!=null ? lists[i].TopItem.Index : 0;
                lists[i].BeginUpdate(); lists[i].SelectedIndices.Clear(); lists[i].VirtualListSize=0; rows[i].Clear();
                enabledCounts[i]=0;
            }
        }
        public void AddRow(string section, string executable, string status, string detected,bool enabled=true,bool canRemove=true) {
            int index=Array.IndexOf(sections,section);
            if (index<0) throw new ArgumentException("Unknown game list section.");
            rows[index].Add(new GameRow(executable,status,detected,enabled,canRemove));
            if(enabled) enabledCounts[index]++;
        }
        void UpdateSectionCaption(int index) {
            tabs.TabPages[index].Text=sections[index]+" ("+enabledCounts[index]+"/"+rows[index].Count+")";
            var list=lists[index];
            list.SetHeaderState(DialogTheme.ColumnCheckState(enabledCounts[index],rows[index].Count));
        }
        static string ExecutableOf(ListViewItem item) { return item.SubItems[GameListView.ExecutableColumn].Text; }
        int FindExecutable(int section,string name) {
            return rows[section].FindIndex(item=>String.Equals(item.Executable,name,StringComparison.OrdinalIgnoreCase));
        }
        void RestoreSelection(int section,string selected,bool reveal) {
            if(String.IsNullOrEmpty(selected)) return;
            int at=FindExecutable(section,selected);
            if(at<0) return;
            var list=lists[section];
            list.SelectedIndices.Add(at); list.Items[at].Focused=true;
            if(reveal) list.EnsureVisible(at);
        }
        public void FinishRows() {
            for (int i=0;i<lists.Length;i++) {
                lists[i].SortGames(rows[i]);
                lists[i].VirtualListSize=rows[i].Count;
                lists[i].EndUpdate(); lists[i].AutomationRowsChanged(); UpdateSectionCaption(i);
                bool hasGames=rows[i].Count>0;
                lists[i].Visible=hasGames || emptyStates[i].Parent==lists[i];
                emptyStates[i].Visible=!hasGames;
                if(hasGames) lists[i].Parent.PerformLayout();
                lists[i].FitColumns();
                RestoreSelection(i,savedSelection[i],false);
                if(savedTop[i]>0 && lists[i].VirtualListSize>0 && lists[i].TopItem!=null)
                    lists[i].TopItem=lists[i].Items[Math.Min(savedTop[i],lists[i].VirtualListSize-1)];
            }
            UpdateActions();
        }
    }
    public static class NightLightReader {
        public static bool? Decode(byte[] data) {
            if(data==null || data.Length<12 || data.Length>4096) return null;
            bool recognized=false;
            // Recognize the known CloudStore state record only. Future layouts
            // must use the schedule fallback rather than guessing a state.
            for(int i=0;i<=data.Length-4;i++) {
                if(data[i]!=0x43 || data[i+1]!=0x42 || data[i+2]!=1 || data[i+3]!=0) continue;
                recognized=true;
                for(int j=i+4;j+1<Math.Min(data.Length,i+14);j++)
                    if(data[j]==0x10 && data[j+1]==0) return true;
            }
            return recognized?(bool?)false:null;
        }
        public static bool? Read() {
            string root=@"Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\";
            string leaf=@"default$windows.data.bluelightreduction.bluelightreductionstate\windows.data.bluelightreduction.bluelightreductionstate";
            foreach(string path in new string[] {root+@"DefaultAccount\Current\"+leaf,root+@"DefaultAccount\Cloud\"+leaf,
                root+@"Cache\DefaultAccount\$$windows.data.bluelightreduction.bluelightreductionstate\Current"}) {
                try {
                    using(var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(path)) {
                        bool? result=Decode(key==null?null:key.GetValue("Data") as byte[]);
                        if(result.HasValue) return result;
                    }
                } catch(System.Security.SecurityException) { } catch(UnauthorizedAccessException) { } catch(System.IO.IOException) { }
            }
            return null;
        }
    }
    public sealed class BrightnessLocationFix {
        public readonly double Latitude,Longitude;
        public readonly DateTime CapturedUtc;
        public BrightnessLocationFix(double latitude,double longitude,DateTime capturedUtc) {
            if(Double.IsNaN(latitude) || Double.IsNaN(longitude) || Math.Abs(latitude)>90 || Math.Abs(longitude)>180)
                throw new ArgumentOutOfRangeException("latitude");
            Latitude=latitude; Longitude=longitude; CapturedUtc=capturedUtc;
        }
    }
    public static class BrightnessLocation {
        public static string HelperPath { private get; set; }
        static readonly object gate=new object();
        static BrightnessLocationFix fix;
        static DateTime nextRead=DateTime.MinValue;
        static bool reading;
        static string status="Location has not been requested.";
        public static string Status { get { lock(gate) return status; } }
        public static BrightnessLocationFix Current {
            get { lock(gate) return fix!=null && DateTime.UtcNow-fix.CapturedUtc<TimeSpan.FromHours(1)?fix:null; }
        }
        public static void Request(bool refresh) {
            lock(gate) {
                if(reading || (!refresh && DateTime.UtcNow<nextRead)) return;
                reading=true; status="Finding your Windows location...";
            }
            ThreadPool.QueueUserWorkItem(delegate {
                BrightnessLocationFix found=null;
                string message="Location unavailable. Check Windows location settings.";
                try {
                    var start=new System.Diagnostics.ProcessStartInfo(HelperPath,"--read-location") {
                        UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true
                    };
                    using(var process=System.Diagnostics.Process.Start(start)) {
                        if(!process.WaitForExit(15000)) process.Kill();
                        else if(process.ExitCode==0) {
                            using(var result=new System.IO.BinaryReader(process.StandardOutput.BaseStream)) {
                                double latitude=result.ReadDouble(), longitude=result.ReadDouble();
                                var captured=new DateTime(result.ReadInt64(),DateTimeKind.Utc);
                                var now=DateTime.UtcNow;
                                if(now-captured<TimeSpan.FromHours(1) && captured<=now.AddMinutes(1)) {
                                    found=new BrightnessLocationFix(latitude,longitude,captured);
                                    message="Windows location ready. Times are calculated on this PC.";
                                }
                            }
                        }
                    }
                } catch(Exception) { /* No IP lookup or guessed location when Windows denies access. */ }
                finally {
                    lock(gate) {
                        fix=found; status=message; reading=false;
                        nextRead=DateTime.UtcNow.AddMinutes(found==null?5:30);
                    }
                }
            });
        }
    }
    public static class BrightnessSun {
        // NOAA fractional-year solar position, with the standard -0.833 degree horizon.
        // https://gml.noaa.gov/grad/solcalc/solareqns.PDF
        public static bool IsDay(DateTime utc,double latitude,double longitude) {
            if(Double.IsNaN(latitude) || Double.IsNaN(longitude) || Math.Abs(latitude)>90 || Math.Abs(longitude)>180)
                throw new ArgumentOutOfRangeException("latitude");
            double radians=Math.PI/180;
            double year=2*Math.PI/(DateTime.IsLeapYear(utc.Year)?366:365)*(utc.DayOfYear-1+(utc.TimeOfDay.TotalHours-12)/24);
            double equation=229.18*(.000075+.001868*Math.Cos(year)-.032077*Math.Sin(year)-.014615*Math.Cos(2*year)-.040849*Math.Sin(2*year));
            double decl=.006918-.399912*Math.Cos(year)+.070257*Math.Sin(year)-.006758*Math.Cos(2*year)+.000907*Math.Sin(2*year)-.002697*Math.Cos(3*year)+.00148*Math.Sin(3*year);
            double angle=(utc.TimeOfDay.TotalMinutes+equation+4*longitude)/4-180;
            double altitude=Math.Sin(latitude*radians)*Math.Sin(decl)+Math.Cos(latitude*radians)*Math.Cos(decl)*Math.Cos(angle*radians);
            return altitude>=Math.Sin(-.833*radians);
        }
        public static DateTime? Crossing(DateTime localDate,double latitude,double longitude,TimeZoneInfo zone,bool sunrise) {
            // Scan UTC and filter the local result. Some zones skip/repeat local midnight.
            var start=DateTime.SpecifyKind(localDate.Date,DateTimeKind.Utc).AddHours(-14);
            var end=DateTime.SpecifyKind(localDate.Date.AddDays(1),DateTimeKind.Utc).AddHours(14);
            bool previous=IsDay(start,latitude,longitude);
            for(var instant=start.AddMinutes(5);instant<=end;instant=instant.AddMinutes(5)) {
                bool current=IsDay(instant,latitude,longitude);
                if(current!=previous && current==sunrise) {
                    var lo=instant.AddMinutes(-5); var hi=instant;
                    while((hi-lo).TotalSeconds>1) {
                        var middle=lo.AddTicks((hi-lo).Ticks/2);
                        if(IsDay(middle,latitude,longitude)==current) hi=middle; else lo=middle;
                    }
                    var local=TimeZoneInfo.ConvertTimeFromUtc(hi,zone);
                    if(local.Date==localDate.Date) return local;
                }
                previous=current;
            }
            return null;
        }
    }
    public sealed class BrightnessCard : Panel {
        public BrightnessCard() { DoubleBuffered=true; }
        protected override void OnPaintBackground(PaintEventArgs e) {
            if(SystemInformation.HighContrast) { base.OnPaintBackground(e); return; }
            e.Graphics.Clear(DialogTheme.Background); e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using(var shape=DialogTheme.Round(new RectangleF(0,0,Width-1,Height-1),10))
            using(var fill=new SolidBrush(DialogTheme.Surface)) e.Graphics.FillPath(fill,shape);
        }
    }
    public sealed class BrightnessTimeInput : UserControl {
        public readonly MaskedTextBox Editor=new MaskedTextBox("00:00");
        readonly DialogButton increase=new DialogButton(),decrease=new DialogButton();
        Font editorFont;
        public BrightnessTimeInput() {
            DoubleBuffered=true; Size=new Size(250,44); TabStop=false;
            Editor.BorderStyle=BorderStyle.None; Editor.TextAlign=HorizontalAlignment.Center;
            UpdateEditorFont(); Editor.AccessibleName="Time in 24-hour format";
            increase.Text="+"; decrease.Text="\u2212";
            increase.StepGlyph=1; decrease.StepGlyph=-1;
            increase.AccessibleName="Increase selected hour or minute"; decrease.AccessibleName="Decrease selected hour or minute";
            Controls.AddRange(new Control[]{Editor,decrease,increase});
            increase.Click+=delegate { Step(1); }; decrease.Click+=delegate { Step(-1); };
            Editor.KeyDown+=delegate(object sender,KeyEventArgs e) {
                if(e.KeyCode==Keys.Up || e.KeyCode==Keys.Down) { Step(e.KeyCode==Keys.Up?1:-1); e.SuppressKeyPress=true; }
            };
            Editor.Enter+=delegate { Editor.AccessibleName=AccessibleName+", 24-hour time"; Invalidate(); }; Editor.Leave+=delegate { Invalidate(); };
            Value=DateTime.Today; LayoutInput();
        }
        public override string Text { get { return Editor==null?"":Editor.Text; } set { if(Editor!=null) Editor.Text=value; } }
        public void Step(int direction) {
            int selected=Editor.SelectionStart<3?0:3;
            DateTime time;
            try { time=Value; } catch(FormatException) { System.Media.SystemSounds.Beep.Play(); return; }
            Value=selected==0?time.AddHours(direction):time.AddMinutes(direction);
            Editor.Focus(); Editor.Select(selected,2);
        }
        void LayoutInput() {
            if(Editor==null) return;
            float scale=Font.Size/10f; int side=(int)Math.Round(34*scale),pad=(int)Math.Round(4*scale);
            decrease.SetBounds(Width-2*side-pad,pad,side,Height-2*pad);
            increase.SetBounds(Width-side-pad,pad,side,Height-2*pad);
            Editor.SetBounds(2*pad,Math.Max(2,(Height-Editor.PreferredHeight)/2),Math.Max(30,decrease.Left-4*pad),Editor.PreferredHeight);
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); LayoutInput(); }
        void UpdateEditorFont() {
            if(Editor==null) return;
            var previous=editorFont; editorFont=new Font("Segoe UI Semibold",Font.Size*1.6f);
            Editor.Font=editorFont; if(previous!=null) previous.Dispose();
        }
        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); UpdateEditorFont(); LayoutInput(); }
        protected override void Dispose(bool disposing) { base.Dispose(disposing); if(disposing && editorFont!=null) { editorFont.Dispose(); editorFont=null; } }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
        protected override void OnPaintBackground(PaintEventArgs e) {
            if(SystemInformation.HighContrast) { base.OnPaintBackground(e); return; }
            // Outside the rounded field, reveal the card; child button corners
            // use this control's BackColor to blend into the field itself.
            e.Graphics.Clear(Parent==null?DialogTheme.Background:Parent.BackColor);
        }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e); e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            var fill=SystemInformation.HighContrast?SystemColors.Window:DialogTheme.Background;
            Editor.BackColor=fill;
            Editor.ForeColor=SystemInformation.HighContrast?SystemColors.WindowText:Enabled?DialogTheme.Text:DialogTheme.Muted;
            using(var shape=DialogTheme.ControlOutline(ClientSize,Font))
            using(var brush=new SolidBrush(fill))
            using(var pen=new Pen(SystemInformation.HighContrast?SystemColors.WindowText:ContainsFocus?DialogTheme.Accent:DialogTheme.Border)) {
                e.Graphics.FillPath(brush,shape); e.Graphics.DrawPath(pen,shape);
            }
        }
        public DateTime Value {
            get {
                DateTime time;
                if(!DateTime.TryParseExact(Text,"HH:mm",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out time))
                    throw new FormatException("Enter a valid time in HH:mm format, for example 08:00 or 18:30.");
                return time;
            }
            set { Text=value.ToString("HH:mm",System.Globalization.CultureInfo.InvariantCulture); }
        }
    }
    public sealed class SdrBrightnessForm : DialogForm {
        public string DisplayId;
        public string PreferenceKey;
        public uint SelectedLevel;
        public bool CanAdjust;
        public bool LevelEdited;
        public uint DayLevel, NightLevel;
        uint readoutLevel;
        public readonly TrackBar DaySlider=new DialogSlider(), NightSlider=new DialogSlider();
        public readonly DialogComboBox Switching=new DialogComboBox();
        public readonly BrightnessTimeInput DayStart=new BrightnessTimeInput(), NightStart=new BrightnessTimeInput();
        public readonly CheckBox Enforce=new DialogCheckBox();
        public readonly Button Calibrate=new DialogButton(ButtonIcon.Calibration), HdrSettings=new DialogButton(ButtonIcon.Settings), NightLightSettings=new DialogButton(ButtonIcon.Night);
        public readonly Button LocationSettings=new DialogButton(ButtonIcon.Location), RefreshLocation=new DialogButton(ButtonIcon.Refresh);
        public readonly Label LocationStatus=new Label();
        public readonly Label Runtime=new Label();
        public readonly Panel Body=new Panel(), Footer=new Panel();
        readonly Label dayValue=new Label(),nightValue=new Label(),scheduleHint=new Label();
        readonly Label dayLabel=new Label(),nightLabel=new Label();
        readonly TableLayoutPanel levelColumn=SettingsColumn(), standaloneRows=SettingsColumn();
        readonly TableLayoutPanel periods=new TableLayoutPanel();
        readonly TableLayoutPanel sliderRows=SettingsColumn();
        readonly Panel manualSliderRow=new Panel {Size=new Size(552,30),Padding=new Padding(8,0,8,0)};
        readonly BrightnessCard switchingCard;
        readonly Label readoutTitle=new Label();
        readonly System.Windows.Forms.Timer locationTimer=new System.Windows.Forms.Timer();
        readonly System.Windows.Forms.Timer saveTimer=new System.Windows.Forms.Timer {Interval=300};
        internal Guid EditId { get; private set; }
        internal event Action EditStarted,SettingsEdited;
        string validationMessage,availabilityMessage;
        DateTime validDayStart=DateTime.Today.AddHours(8),validNightStart=DateTime.Today.AddHours(18);
        string solarSummary="",solarKey="";
        bool busy, hdrOff;
        public string SwitchingMode { get { return Switching.ValueIndex==1?"Schedule":Switching.ValueIndex==2?"NightLight":Switching.ValueIndex==3?"SunriseSunset":"Manual"; } }
        public readonly TrackBar Slider = new DialogSlider();
        public readonly CheckBox Restore = new DialogCheckBox();
        public readonly Label Status=new Label {TextAlign=ContentAlignment.MiddleLeft};
        readonly Label value = new Label();
        bool initializing = true;

        public SdrBrightnessForm(string name, string displayId, string preferenceKey, uint level, bool restore) {
            EditId=Guid.NewGuid();
            DisplayId=displayId; PreferenceKey=preferenceKey; SelectedLevel=level; readoutLevel=level;
            Text="SDR brightness"; Font=new Font("Segoe UI",10);
            AutoScaleDimensions=new SizeF(96,96); AutoScaleMode=AutoScaleMode.Dpi;
            ClientSize=new Size(600,906); FormBorderStyle=FormBorderStyle.FixedDialog;
            MaximizeBox=false; MinimizeBox=false; StartPosition=FormStartPosition.CenterScreen;
            Body.Dock=DockStyle.Fill; Body.AutoScroll=true;
            Footer.Dock=DockStyle.Bottom; Footer.Height=64;
            Controls.Add(Body); Controls.Add(Footer);
            var title=DialogTheme.Heading("SDR brightness",0,0,530);
            var monitor=DialogTheme.Caption(name,0,0,530,26); monitor.AutoEllipsis=true;
            var readout=new TableLayoutPanel {Size=new Size(552,66),ColumnCount=2,RowCount=1};
            readout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            readout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            readout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            value.AutoSize=true; value.Font=new Font("Segoe UI Semibold",26);
            value.Margin=new Padding(0,0,12,0);
            var caption=new Panel {Dock=DockStyle.Fill,Margin=Padding.Empty};
            readoutTitle.SetBounds(0,2,300,22); readoutTitle.AutoSize=true; readoutTitle.Font=new Font("Segoe UI Semibold",11);
            Runtime.Dock=DockStyle.Bottom; Runtime.Height=40; Runtime.Tag="muted"; Runtime.AutoEllipsis=true;
            caption.Controls.AddRange(new Control[]{readoutTitle,Runtime});
            readout.Controls.Add(value,0,0); readout.Controls.Add(caption,1,0);
            DialogSlider.AddBrightnessRow(manualSliderRow,Slider,manualSliderRow.DisplayRectangle,"SDR content brightness");
            Slider.Value=LevelPercent(level);
            Slider.ValueChanged += delegate { if (!initializing) { SelectedLevel=(uint)(1000+50*Slider.Value); LevelEdited=true; } UpdateValue(); };
            periods.Size=new Size(552,126); periods.ColumnCount=2; periods.RowCount=1;
            periods.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            periods.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
            periods.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
            var dayCard=PeriodCard("Day",ButtonIcon.Brightness,DaySlider,dayValue);
            var nightCard=PeriodCard("Night",ButtonIcon.Night,NightSlider,nightValue);
            dayCard.Margin=new Padding(0,0,5,0); nightCard.Margin=new Padding(5,0,0,0);
            periods.Controls.Add(dayCard,0,0); periods.Controls.Add(nightCard,1,0);
            DayLevel=NightLevel=level;
            DaySlider.Value=NightSlider.Value=Slider.Value;
            DaySlider.ValueChanged+=delegate { if(!initializing) DayLevel=(uint)(1000+50*DaySlider.Value); UpdateValue(); };
            NightSlider.ValueChanged+=delegate { if(!initializing) NightLevel=(uint)(1000+50*NightSlider.Value); UpdateValue(); };
            var switching=switchingCard=new BrightnessCard {Size=new Size(552,188)};
            var heading=new Label {Text="Switching",Font=new Font("Segoe UI Semibold",11),Left=16,AutoSize=true,TextAlign=ContentAlignment.MiddleLeft};
            switching.Controls.Add(heading);
            Switching.Items.AddRange(new object[]{"Manual","Custom schedule","Follow Windows Night Light","Sunrise & sunset (location)"});
            Switching.Top=12; Switching.SelectedIndex=0;
            Switching.SelectedIndexChanged+=delegate {
                if(!initializing && Switching.SelectedIndex==0) {
                    // Manual mode disables the time fields. Discard an invalid time draft.
                    try { RememberScheduleTimes(); }
                    catch(FormatException) { DayStart.Value=validDayStart; NightStart.Value=validNightStart; }
                }
                RefreshControls(); UpdateValue();
            };
            dayLabel.Text="Day starts"; dayLabel.SetBounds(16,60,250,24);
            nightLabel.Text="Night starts"; nightLabel.SetBounds(286,60,250,24);
            dayLabel.Tag=nightLabel.Tag="muted";
            DayStart.SetBounds(16,86,250,46); NightStart.SetBounds(286,86,250,46);
            DayStart.Value=DateTime.Today.AddHours(8); NightStart.Value=DateTime.Today.AddHours(18);
            DayStart.AccessibleName="Day starts"; NightStart.AccessibleName="Night starts";
            scheduleHint.Location=new Point(16,140); scheduleHint.Tag="muted";
            scheduleHint.TextChanged+=delegate { switching.PerformLayout(); };
            LocationStatus.SetBounds(16,182,520,38); LocationStatus.Tag="muted";
            RefreshLocation.Text="Refresh location"; RefreshLocation.SetBounds(16,228,250,32);
            LocationSettings.Text="Windows location settings"; LocationSettings.SetBounds(286,228,250,32);
            RefreshLocation.Click+=delegate { BrightnessLocation.Request(true); RefreshLocationStatus(); };
            switching.Controls.AddRange(new Control[]{Switching,dayLabel,DayStart,nightLabel,NightStart,scheduleHint,LocationStatus,RefreshLocation,LocationSettings});
            switching.Layout+=delegate {
                int pad=DayStart.Left, width=Math.Max(0,switching.ClientSize.Width-2*pad);
                int fields=Math.Max(0,width-pad), half=fields/2;
                heading.Top=Switching.Top+(Switching.Height-heading.Height)/2;
                Switching.Left=pad+width-Switching.Width;
                scheduleHint.Width=LocationStatus.Width=width;
                // Keep the extra height of wrapped lines without adding the label's default padding.
                int wrapHeight=scheduleHint.GetPreferredSize(new Size(width,0)).Height-scheduleHint.PreferredHeight;
                scheduleHint.Height=scheduleHint.Font.Height+wrapHeight;
                int gap=scheduleHint.Top-DayStart.Bottom;
                LocationStatus.Top=scheduleHint.Bottom+gap;
                RefreshLocation.Top=LocationSettings.Top=LocationStatus.Bottom+gap;
                switching.Height=(SwitchingMode=="SunriseSunset"?RefreshLocation.Bottom:scheduleHint.Bottom)+Switching.Top;
                dayLabel.Width=DayStart.Width=RefreshLocation.Width=half;
                nightLabel.Left=NightStart.Left=LocationSettings.Left=DayStart.Right+pad;
                nightLabel.Width=NightStart.Width=LocationSettings.Width=fields-half;
            };
            var behavior=new Panel {Size=new Size(552,96)};
            behavior.Controls.Add(new Label {Text="Restore brightness",Font=new Font("Segoe UI Semibold",11),AutoSize=true,Location=new Point(0,2)});
            Restore.Text="When HDR turns on";
            Restore.SetBounds(0,28,552,30); Restore.Checked=restore;
            Restore.Enabled=!String.IsNullOrEmpty(preferenceKey) && level>=1000 && level<=6000;
            Enforce.Text="After brightness is changed elsewhere"; Enforce.SetBounds(0,60,552,30);
            Restore.Anchor=Enforce.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
            behavior.Controls.AddRange(new Control[]{Restore,Enforce});
            AddSettingsRow(sliderRows,manualSliderRow);
            AddSettingsRow(sliderRows,periods);
            foreach(Control c in new Control[]{readout,sliderRows,Status,behavior}) AddSettingsRow(levelColumn,c);
            sliderRows.Margin=Padding.Empty;
            Calibrate.Text="Windows HDR Calibration";
            HdrSettings.Text="Windows HDR settings";
            HdrSettings.Height=36;
            NightLightSettings.Text="Night Light settings";
            Status.Height=48; Status.AutoEllipsis=false;
            var shortcuts=new TableLayoutPanel {Size=new Size(552,36),ColumnCount=2,RowCount=1};
            shortcuts.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            shortcuts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50)); shortcuts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
            Calibrate.Dock=NightLightSettings.Dock=DockStyle.Fill;
            Calibrate.Margin=Padding.Empty; NightLightSettings.Margin=new Padding(6,0,0,0);
            shortcuts.Controls.Add(Calibrate,0,0); shortcuts.Controls.Add(NightLightSettings,1,0);
            shortcuts.SetColumnSpan(Calibrate,2);
            Switching.SelectedIndexChanged+=delegate {
                if(SettingsColumns!=null) return;
                bool split=SwitchingMode=="NightLight";
                Calibrate.Margin=new Padding(0,0,split?NightLightSettings.Margin.Left:0,0);
                shortcuts.SetColumnSpan(Calibrate,split?1:2);
            };
            standaloneRows.Padding=new Padding(16,16,16,0);
            foreach(Control c in new Control[]{title,monitor,levelColumn,switching,shortcuts,HdrSettings}) AddSettingsRow(standaloneRows,c);
            Body.Controls.Add(standaloneRows);
            var close=new DialogButton(ButtonIcon.Close) { Text="Close", Bounds=new Rectangle(462,14,114,36), Anchor=AnchorStyles.Top|AnchorStyles.Right, DialogResult=DialogResult.Cancel };
            close.Click += delegate { CloseSettings(); };
            CancelButton=close;
            Status.Tag="muted";
            Footer.Controls.Add(close);
            DialogTheme.Apply(this);
            foreach(Control card in new Control[]{dayCard,nightCard,switching}) if(!SystemInformation.HighContrast) {
                card.BackColor=DialogTheme.Surface;
                foreach(Control child in card.Controls) child.BackColor=child is BrightnessTimeInput?DialogTheme.Background:DialogTheme.Surface;
            }
            if(!SystemInformation.HighContrast) value.ForeColor=DialogTheme.Accent;
            foreach(var slider in new[]{Slider,DaySlider,NightSlider}) {
                slider.ValueChanged+=QueueSave;
                slider.MouseCaptureChanged+=delegate { if(!slider.Capture) CommitEdits(); };
            }
            DayStart.Editor.TextChanged+=QueueSave; NightStart.Editor.TextChanged+=QueueSave;
            Restore.CheckedChanged+=QueueSave; Enforce.CheckedChanged+=QueueSave;
            Switching.SelectedIndexChanged+=QueueSave;
            saveTimer.Tick+=delegate { if(!Slider.Capture && !DaySlider.Capture && !NightSlider.Capture) CommitEdits(); };
            initializing=false; UpdateValue(); RefreshControls();
            locationTimer.Interval=1000; locationTimer.Tick+=delegate { if(Visible && SwitchingMode=="SunriseSunset") RefreshLocationStatus(); };
            Shown+=delegate { locationTimer.Start(); };
            Disposed+=delegate { locationTimer.Dispose(); saveTimer.Dispose(); };
            Load+=delegate { var area=Screen.FromControl(this).WorkingArea; if(TopLevel && Height>area.Height-24) { Height=Math.Max(400,area.Height-24); Top=area.Top+12; } };
        }
        void QueueSave(object sender,EventArgs e) {
            if(initializing || SettingsEdited==null) return;
            // Ignore acknowledgements for an older edit, even if only a checkbox or time changed.
            EditId=Guid.NewGuid();
            if(EditStarted!=null) EditStarted();
            saveTimer.Stop();
            saveTimer.Start();
        }
        void RememberScheduleTimes() {
            var day=DayStart.Value; var night=NightStart.Value;
            if(day.TimeOfDay==night.TimeOfDay) throw new FormatException("Day and night must start at different times.");
            validDayStart=day; validNightStart=night;
        }
        internal void CommitEdits() {
            if(!saveTimer.Enabled) return;
            saveTimer.Stop();
            try {
                RememberScheduleTimes();
                validationMessage=null;
                SettingsEdited();
            } catch(FormatException error) { validationMessage=error.Message; }
            Status.Text=validationMessage ?? availabilityMessage;
        }
        // The shared window has room for two columns. Keep the same controls and
        // validation as the narrow editor and let each column wrap independently.
        internal TableLayoutPanel SettingsColumns { get; private set; }
        internal void UseSettingsLayout() {
            Body.SuspendLayout();
            Footer.Hide(); CancelButton=null;
            var columns=new TableLayoutPanel {Dock=DockStyle.Top,AutoSize=true,ColumnCount=2,RowCount=1};
            SettingsColumns=columns;
            var left=levelColumn; var right=SettingsColumn();
            left.Margin=new Padding(0,0,7,0); right.Margin=new Padding(7,0,0,0);
            // Both columns need room for the longer restore checkbox when Windows caps the editor width.
            Body.Layout+=delegate {
                int label=TextRenderer.MeasureText(Enforce.Text,Enforce.Font).Width;
                Body.AutoScrollMinSize=new Size(2*(label+DialogCheckBox.LabelInset(Enforce.Font)+left.Margin.Right),0);
            };
            columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
            columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
            columns.Controls.Add(left,0,0); columns.Controls.Add(right,1,0);
            LocationSettings.Text="Location settings";
            Calibrate.Dock=NightLightSettings.Dock=DockStyle.None;
            Calibrate.Height=NightLightSettings.Height=36;
            foreach(Control c in new Control[]{switchingCard,Calibrate,HdrSettings,NightLightSettings}) AddSettingsRow(right,c);
            Body.Controls.Add(columns);
            standaloneRows.Dispose();
            Body.ResumeLayout(true);
        }
        static TableLayoutPanel SettingsColumn() {
            var column=new TableLayoutPanel {AutoSize=true,ColumnCount=1,Dock=DockStyle.Top};
            column.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            return column;
        }
        static void AddSettingsRow(TableLayoutPanel column,Control control) {
            control.Margin=new Padding(0,0,0,12);
            control.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
            column.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            column.Controls.Add(control,0,column.RowCount++);
        }
        static BrightnessCard PeriodCard(string label,ButtonIcon glyph,TrackBar slider,Label number) {
            var card=new BrightnessCard {Size=new Size(260,126),Dock=DockStyle.Fill};
            var icon=new Label {Bounds=new Rectangle(12,10,24,26)};
            icon.Paint+=delegate(object sender,PaintEventArgs e) {
                int side=icon.Width*3/4;
                UiIcons.Draw(e.Graphics,glyph,(icon.Width-side)/2,(icon.Height-side)/2,side,
                    SystemInformation.HighContrast?icon.ForeColor:Color.Empty,icon.BackColor);
            };
            var title=new Label {Text=label,Font=new Font("Segoe UI Semibold",11),Location=new Point(40,12),AutoSize=true};
            number.SetBounds(12,42,card.ClientSize.Width-24,40); number.Font=new Font("Segoe UI Semibold",21);
            number.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
            card.Controls.AddRange(new Control[]{icon,title,number});
            DialogSlider.AddBrightnessRow(card,slider,new Rectangle(8,86,244,30),label+" SDR brightness");
            return card;
        }
        public void LoadSettings(uint day,uint night,string mode,int dayStart,int nightStart,bool enforce) {
            initializing=true; DayLevel=day; NightLevel=night;
            DaySlider.Value=LevelPercent(day);
            NightSlider.Value=LevelPercent(night);
            Switching.SelectedIndex=mode=="Schedule"?1:mode=="NightLight"?2:mode=="SunriseSunset"?3:0;
            DayStart.Value=validDayStart=DateTime.Today.AddMinutes(dayStart);
            NightStart.Value=validNightStart=DateTime.Today.AddMinutes(nightStart);
            Enforce.Checked=enforce; initializing=false; UpdateValue(); RefreshControls();
        }
        static int LevelPercent(uint level) { return (int)Math.Max(0,Math.Min(100,((long)level-1000+25)/50)); }
        void UpdateValue() {
            bool manual=Switching.ValueIndex==0 && CanAdjust;
            readoutTitle.Text=!CanAdjust && readoutLevel!=0 ? "Last used brightness" : manual?"Manual brightness":"Current brightness";
            value.Text=manual ? Slider.Value+"%" : readoutLevel==0?"\u2014":LevelPercent(readoutLevel)+"%";
            value.AccessibleName=readoutTitle.Text+" "+(value.Text=="\u2014"?"unavailable":value.Text);
            dayValue.Text=DayLevel==0?"--":DaySlider.Value+"%"; nightValue.Text=NightLevel==0?"--":NightSlider.Value+"%";
        }
        public void SetReadoutLevel(uint level) { readoutLevel=level; UpdateValue(); }
        public void InitializeLevel(uint level) {
            if (SelectedLevel!=0 && (CanAdjust || LevelEdited)) return;
            initializing=true; SelectedLevel=level;
            Slider.Value=LevelPercent(level);
            if(DayLevel==0) { DayLevel=level; DaySlider.Value=Slider.Value; }
            if(NightLevel==0) { NightLevel=level; NightSlider.Value=Slider.Value; }
            initializing=false; UpdateValue();
        }
        public void RefreshAvailability(bool available, bool busy, string message, bool hdrOff=false) {
            CanAdjust=available; this.busy=busy; this.hdrOff=hdrOff;
            // Move the thumb for display only. A history refresh must never queue an edit.
            initializing=true;
            Slider.Value=LevelPercent(hdrOff ? readoutLevel : SelectedLevel);
            initializing=false;
            Restore.Enabled=!String.IsNullOrEmpty(PreferenceKey) && SelectedLevel>=1000 && SelectedLevel<=6000 && !busy;
            availabilityMessage=message;
            Status.Text=validationMessage ?? availabilityMessage;
            RefreshControls(); UpdateValue();
        }
        void RefreshControls() {
            bool known=SelectedLevel>=1000 && SelectedLevel<=6000;
            bool scheduled=Switching.ValueIndex>0;
            NightLightSettings.Visible=SwitchingMode=="NightLight";
            manualSliderRow.Visible=hdrOff || (!scheduled && CanAdjust);
            periods.Visible=scheduled && known;
            // Reserve the automatic mode's rows so switching modes doesn't move the controls below.
            int periodsHeight=known ? periods.Height+periods.Margin.Vertical : 0;
            int trackHeight=manualSliderRow.Height+manualSliderRow.Margin.Vertical;
            sliderRows.MinimumSize=new Size(0,hdrOff ? trackHeight+periodsHeight : CanAdjust ? periodsHeight : 0);
            Slider.Enabled=CanAdjust && !busy && !scheduled;
            DaySlider.Enabled=NightSlider.Enabled=known && !busy && scheduled;
            Switching.Enabled=known && !busy && !String.IsNullOrEmpty(PreferenceKey);
            DayStart.Enabled=NightStart.Enabled=scheduled && !busy;
            Enforce.Enabled=known && !busy && !String.IsNullOrEmpty(PreferenceKey);
            bool location=SwitchingMode=="SunriseSunset";
            dayLabel.Text=location?"Fallback day starts":"Day starts";
            nightLabel.Text=location?"Fallback night starts":"Night starts";
            LocationStatus.Visible=RefreshLocation.Visible=LocationSettings.Visible=location;
            RefreshLocation.Enabled=LocationSettings.Enabled=!busy;
            scheduleHint.Text=location?"Day at sunrise, night at sunset. These 24-hour times are the fallback.":SwitchingMode=="NightLight"?"24-hour local time. Used if Night Light cannot be read.":scheduled?"24-hour local time. Select hours or minutes; use + / - or arrow keys.":"Use the manual brightness slider to adjust the level.";
            if(location && !initializing && Visible) RefreshLocationStatus();
        }
        public void RefreshLocationStatus() {
            BrightnessLocation.Request(false);
            var fix=BrightnessLocation.Current;
            if(fix==null) { LocationStatus.Text=BrightnessLocation.Status+" Using fallback times."; return; }
            var zone=TimeZoneInfo.Local;
            string key=DateTime.Today.Ticks+"|"+fix.CapturedUtc.Ticks+"|"+zone.ToSerializedString();
            if(key!=solarKey) {
                var rise=BrightnessSun.Crossing(DateTime.Today,fix.Latitude,fix.Longitude,zone,true);
                var set=BrightnessSun.Crossing(DateTime.Today,fix.Latitude,fix.Longitude,zone,false);
                solarSummary="Today: sunrise "+(rise.HasValue?rise.Value.ToString("HH:mm"):"none")+"  /  sunset "+(set.HasValue?set.Value.ToString("HH:mm"):"none")+" (local time)";
                solarKey=key;
            }
            LocationStatus.Text=solarSummary+"\nWindows location; calculated on this PC.";
        }
    }
    public sealed class CommunityListDownload {
        public string Result { get; private set; }
        public string Error { get; private set; }
        public volatile bool Finished;
        public void Start() {
            System.Threading.ThreadPool.QueueUserWorkItem(delegate {
                try {
                    System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
                    var request = (System.Net.HttpWebRequest)System.Net.WebRequest.Create("https://raw.githubusercontent.com/notuxius/hdr-control/main/HdrApps.community.txt");
                    request.UserAgent = "HdrContextMenu";
                    request.Accept = "text/plain";
                    request.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
                    request.Timeout = 10000;
                    request.ReadWriteTimeout = 10000;
                    // Bound both total download time and bytes, including chunked responses.
                    using (var deadline = new System.Threading.Timer(delegate { request.Abort(); }, null, 20000, System.Threading.Timeout.Infinite))
                    using (var response = request.GetResponse()) {
                        const int limit = 1024 * 1024;
                        if (response.ContentLength > limit) throw new System.IO.InvalidDataException("Community list is too large.");
                        using (var stream = response.GetResponseStream())
                        using (var data = new System.IO.MemoryStream()) {
                            var buffer = new byte[8192];
                            int read;
                            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0) {
                                if (data.Length + read > limit) throw new System.IO.InvalidDataException("Community list is too large.");
                                data.Write(buffer, 0, read);
                            }
                            Result = new System.Text.UTF8Encoding(false, true).GetString(data.ToArray()).TrimStart('\uFEFF');
                        }
                    }
                } catch (System.Net.WebException ex) {
                    if (ex.Response != null) ex.Response.Close();
                    Error = ex.Message;
                } catch (Exception ex) { Error = ex.Message; }
                finally { Finished = true; }
            });
        }
    }
    public sealed class UpdateCheck {
        public string Result { get; private set; }
        public string Error { get; private set; }
        public bool NoRelease { get; private set; }
        public volatile bool Finished;
        public void Start() {
            System.Threading.ThreadPool.QueueUserWorkItem(delegate {
                try {
                    System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
                    var request = (System.Net.HttpWebRequest)System.Net.WebRequest.Create("https://api.github.com/repos/notuxius/hdr-control/releases/latest");
                    request.UserAgent = "HdrContextMenu";
                    request.Accept = "application/vnd.github+json";
                    request.Timeout = 10000;
                    request.ReadWriteTimeout = 10000;
                    using (var response = request.GetResponse())
                    using (var reader = new System.IO.StreamReader(response.GetResponseStream())) Result = reader.ReadToEnd();
                } catch (System.Net.WebException ex) {
                    using (var response = ex.Response as System.Net.HttpWebResponse) {
                        if (response != null && response.StatusCode == System.Net.HttpStatusCode.NotFound) NoRelease = true;
                        else Error = ex.Message;
                    }
                } catch (Exception ex) { Error = ex.Message; }
                finally { Finished = true; }
            });
        }
    }
    public static class TrayIconPosition {
        // https://learn.microsoft.com/windows/win32/api/shellapi/nf-shellapi-shell_notifyicongetrect
        // Windows PowerShell uses .NET Framework's HWND + numeric NotifyIcon ID.
        [StructLayout(LayoutKind.Sequential)]
        struct Identifier { public uint Size; public IntPtr Window; public uint Id; public Guid Guid; }
        [StructLayout(LayoutKind.Sequential)]
        struct NativeRect { public int Left, Top, Right, Bottom; }
        [DllImport("shell32.dll")]
        static extern int Shell_NotifyIconGetRect(ref Identifier identifier, out NativeRect bounds);
        static readonly FieldInfo WindowField = typeof(NotifyIcon).GetField("window", BindingFlags.Instance | BindingFlags.NonPublic);
        static readonly FieldInfo IdField = typeof(NotifyIcon).GetField("id", BindingFlags.Instance | BindingFlags.NonPublic);
        static readonly MethodInfo UpdateIconMethod = typeof(NotifyIcon).GetMethod("UpdateIcon", BindingFlags.Instance | BindingFlags.NonPublic);
        public static void Refresh(NotifyIcon icon) {
            // The Icon setter ignores identical instances. .NET Framework's
            // update path republishes the current image without removing the
            // tray entry, changing its position, or allocating another HICON.
            if (icon != null && icon.Visible && UpdateIconMethod != null)
                UpdateIconMethod.Invoke(icon, new object[] { true });
        }
        public static bool TryGetBounds(NotifyIcon icon, out Rectangle bounds) {
            bounds = Rectangle.Empty;
            if (icon == null || !icon.Visible || WindowField == null || IdField == null) return false;
            var window = WindowField.GetValue(icon) as NativeWindow;
            if (window == null || window.Handle == IntPtr.Zero) return false;
            var identifier = new Identifier {
                Size = (uint)Marshal.SizeOf(typeof(Identifier)), Window = window.Handle,
                Id = unchecked((uint)(int)IdField.GetValue(icon)), Guid = Guid.Empty
            };
            NativeRect rect;
            if (Shell_NotifyIconGetRect(ref identifier, out rect) != 0 || rect.Right <= rect.Left || rect.Bottom <= rect.Top) return false;
            bounds = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
            return true;
        }
    }
    public sealed class TrayPressTracker : IDisposable {
        [StructLayout(LayoutKind.Sequential)]
        struct RawDevice { public ushort Page,Usage; public uint Flags; public IntPtr Target; }
        [StructLayout(LayoutKind.Sequential)]
        struct NativeMessage { public IntPtr Window; public uint Message; public UIntPtr WParam; public IntPtr LParam; public uint Time; public Point Point; public uint Private; }
        [DllImport("user32.dll", SetLastError=true)]
        static extern bool RegisterRawInputDevices(RawDevice[] devices,uint count,uint size);
        [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr input,uint command,IntPtr data,ref uint size,uint headerSize);
        [DllImport("user32.dll")] static extern int GetMessagePos();
        [DllImport("user32.dll")] static extern int GetMessageTime();
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] static extern bool PeekMessage(out NativeMessage message,IntPtr window,uint min,uint max,uint remove);
        [DllImport("user32.dll")] static extern int GetMessage(out NativeMessage message,IntPtr window,uint min,uint max);
        [DllImport("user32.dll")] static extern bool TranslateMessage(ref NativeMessage message);
        [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref NativeMessage message);
        [DllImport("user32.dll")] static extern bool PostThreadMessage(uint thread,uint message,UIntPtr wParam,IntPtr lParam);
        sealed class PressState {
            public readonly Rectangle Anchor;
            public readonly int VisibleMenu;
            public readonly int DismissedMenu,DismissedAt;
            public PressState(Rectangle anchor,int visibleMenu,int dismissedMenu,int dismissedAt) { Anchor=anchor; VisibleMenu=visibleMenu; DismissedMenu=dismissedMenu; DismissedAt=dismissedAt; }
        }
        sealed class InputWindow : NativeWindow, IDisposable {
            readonly TrayPressTracker owner;
            readonly IntPtr buffer=Marshal.AllocHGlobal(64);
            public InputWindow(TrayPressTracker owner) {
                this.owner=owner;
                CreateHandle(new CreateParams {Caption="HDR mouse notifications",Parent=new IntPtr(-3)});
            }
            protected override void WndProc(ref Message m) {
                if(m.Msg==0x00ff) {
                    uint size=64,header=(uint)(8+2*IntPtr.Size);
                    uint read=GetRawInputData(m.LParam,0x10000003,buffer,ref size,header);
                    if(read!=UInt32.MaxValue && read>=header+24 && Marshal.ReadInt32(buffer)==0) {
                        int buttons=(ushort)Marshal.ReadInt16(buffer,(int)header+4);
                        if((buttons&0x15)!=0) { // Left, right, or middle button down; never keyboard input.
                            int position=GetMessagePos();
                            owner.CapturePressAt(new Point((short)position,(short)(position>>16)),GetMessageTime());
                        }
                    }
                }
                base.WndProc(ref m);
            }
            public void Dispose() { DestroyHandle(); Marshal.FreeHGlobal(buffer); }
        }
        readonly NotifyIcon icon;
        readonly ContextMenuStrip controls, settings;
        volatile bool listening;
        readonly Thread inputThread;
        uint inputThreadId;
        volatile PressState state;
        Exception startupError;
        bool disposed;
        Rectangle anchor;
        int menuAtPress;
        public bool IsListening { get { return listening; } }
        public TrayPressTracker(NotifyIcon icon, ContextMenuStrip controls, ContextMenuStrip settings) {
            this.icon=icon; this.controls=controls; this.settings=settings;
            PublishState(null,EventArgs.Empty);
            // Raw input is asynchronous. Unlike a managed WH_MOUSE_LL callback,
            // CLR pauses and process enumeration cannot stall the system cursor.
            using(var ready=new ManualResetEvent(false)) {
                inputThread=new Thread(delegate() { Listen(ready); });
                inputThread.IsBackground=true; inputThread.Name="HDR tray input observer";
                inputThread.SetApartmentState(ApartmentState.STA);
                inputThread.Start(); ready.WaitOne();
            }
            if(startupError!=null) throw new InvalidOperationException("Could not start tray mouse observer.",startupError);
            controls.VisibleChanged+=PublishState; settings.VisibleChanged+=PublishState;
        }
        void Listen(ManualResetEvent ready) {
            InputWindow window=null;
            try {
                NativeMessage message;
                PeekMessage(out message,IntPtr.Zero,0,0,0); // Create the thread message queue before shutdown can be posted.
                inputThreadId=GetCurrentThreadId();
                window=new InputWindow(this);
                listening=RegisterRawInputDevices(new[]{new RawDevice {Page=1,Usage=2,Flags=0x100 /* INPUTSINK */,Target=window.Handle}},1,(uint)Marshal.SizeOf(typeof(RawDevice)));
                if(!listening) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            } catch(Exception error) { startupError=error; }
            finally { ready.Set(); }
            try {
                if(!listening) return;
                NativeMessage message;
                while(GetMessage(out message,IntPtr.Zero,0,0)>0) { TranslateMessage(ref message); DispatchMessage(ref message); }
            } finally {
                if(listening) RegisterRawInputDevices(new[]{new RawDevice {Page=1,Usage=2,Flags=1 /* REMOVE */}},1,(uint)Marshal.SizeOf(typeof(RawDevice)));
                listening=false;
                if(window!=null) window.Dispose();
            }
        }
        void PublishState(object sender,EventArgs e) {
            int visible=controls.Visible ? 1 : settings.Visible ? 2 : 0;
            PressState previous=state;
            int dismissed=previous==null?0:previous.DismissedMenu,when=previous==null?0:previous.DismissedAt;
            if(visible==0 && previous!=null && previous.VisibleMenu!=0) { dismissed=previous.VisibleMenu; when=Environment.TickCount; }
            state=new PressState(anchor,visible,dismissed,when);
        }
        public void RefreshAnchor() { TrayIconPosition.TryGetBounds(icon, out anchor); PublishState(null,EventArgs.Empty); }
        public void CapturePress(Point point) {
            PressState current=state;
            Interlocked.Exchange(ref menuAtPress,current.Anchor.Contains(point) ? current.VisibleMenu : 0);
        }
        internal void CapturePressAt(Point point,int timestamp) {
            PressState current=state;
            int visible=current.VisibleMenu;
            // The queued notification may arrive just after Explorer dismisses
            // the menu. Recover the state at the original input timestamp.
            int age=unchecked(current.DismissedAt-timestamp);
            if(visible==0 && age>=0 && age<=250) visible=current.DismissedMenu;
            Interlocked.Exchange(ref menuAtPress,current.Anchor.Contains(point)?visible:0);
        }
        public bool ConsumeHide(ContextMenuStrip requested) {
            int pressed=Interlocked.Exchange(ref menuAtPress,0);
            return requested.Visible || pressed==(requested==controls ? 1 : 2);
        }
        public void Dispose() {
            if(disposed) return;
            disposed=true;
            controls.VisibleChanged-=PublishState; settings.VisibleChanged-=PublishState;
            PostThreadMessage(inputThreadId,0x0012 /* WM_QUIT */,UIntPtr.Zero,IntPtr.Zero);
            inputThread.Join(1000);
            Interlocked.Exchange(ref menuAtPress,0);
        }
    }
    public sealed class TrayPopupMenu : ContextMenuStrip {
        [DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
        Padding surfacePadding = new Padding(6);
        Point popupAnchor;
        public NotifyIcon AnchorIcon { get; set; }
        public bool ShowActionIcons { get; set; }
        public bool TransitionsDisabled { get; private set; }
        protected override void OnHandleCreated(EventArgs e) {
            base.OnHandleCreated(e);
            // These popups are repositioned and reparented by WinForms. DWM's
            // transition can briefly animate that intermediate geometry on
            // close. Disable transitions only for our popup windows.
            TransitionsDisabled = DialogForm.DisableWindowTransitions(Handle);
        }
        protected override Padding DefaultPadding { get { return surfacePadding; } }
        public void SetSurfacePadding(Padding value) { surfacePadding = value; Padding = value; }
        protected override void OnClosing(ToolStripDropDownClosingEventArgs e) {
            base.OnClosing(e);
            // Hide the native surface before WinForms resets/reparents it, so
            // no intermediate collapsed frame is presented during teardown.
            if (!e.Cancel && IsHandleCreated)
                SetWindowPos(Handle, IntPtr.Zero, 0,0,0,0, 0x97 /* HIDEWINDOW|NOACTIVATE|NOZORDER|NOMOVE|NOSIZE */);
        }
        public static Point CenteredLocation(Point anchor, Size size, Rectangle workArea, int gap) {
            int x = anchor.X - size.Width / 2;
            int y = anchor.Y - size.Height - gap;
            return new Point(
                Math.Max(workArea.Left, Math.Min(x, workArea.Right - size.Width)),
                Math.Max(workArea.Top, Math.Min(y, workArea.Bottom - size.Height)));
        }
        protected override void OnOpening(System.ComponentModel.CancelEventArgs e) {
            popupAnchor = Cursor.Position;
            Rectangle iconBounds;
            if (TrayIconPosition.TryGetBounds(AnchorIcon, out iconBounds))
                popupAnchor = new Point(iconBounds.Left + iconBounds.Width / 2, iconBounds.Top);
            base.OnOpening(e);
        }
        protected override void OnOpened(EventArgs e) {
            // NotifyIcon still owns focus and dismissal. Reposition only the
            // root popup after native placement and final menu layout.
            if (AnchorIcon != null) {
                int gap;
                using (var g = CreateGraphics()) { gap = (int)Math.Round(6 * g.DpiY / 96); }
                Location = CenteredLocation(popupAnchor, Size, Screen.FromPoint(popupAnchor).WorkingArea, gap);
            }
            base.OnOpened(e);
        }
    }
    public sealed class TrayStatusItem : ToolStripMenuItem {
        public override bool CanSelect { get { return false; } }
        const string TooltipPrefix = "HDR Control - ";
        public string TrayIconText { get { return TooltipPrefix + Text; } }
        public string AutomationDecision { get; private set; }

        public void SetCombinedStatus(string hdr, string decision) {
            Tag = hdr;
            if (hdr == "HDR: Unavailable" || hdr == "HDR: Temporarily unreadable") {
                AutomationDecision = null;
                Text = hdr;
                return;
            }
            AutomationDecision = decision;
            string detail = decision;
            switch (decision) {
                case null: case "": detail = "Unknown"; break;
                case "Automatic HDR is paused": detail = "Paused"; break;
                case "Automatic HDR: idle": detail = "Idle"; break;
                case "Automation waiting: app list or process scan failed": detail = "App list or process scan failed"; break;
            }
            string label = hdr + " \u00b7 Auto: " + detail;
            // The same label is used by the .NET Framework NotifyIcon (63 characters maximum).
            int maxLength = 63 - TooltipPrefix.Length;
            Text = label.Length > maxLength ? label.Substring(0, maxLength - 3) + "..." : label;
        }
    }
    // Keep native ToolStrip menus for keyboard navigation and tray dismissal.
    public sealed class TrayMenuRenderer : ToolStripProfessionalRenderer {
        static readonly Color Surface = Color.FromArgb(32, 34, 39);
        static readonly Color Hover = Color.FromArgb(51, 55, 63);
        static readonly Color Border = Color.FromArgb(67, 72, 81);
        static readonly Color Text = Color.FromArgb(239, 242, 247);
        static readonly Color Muted = Color.FromArgb(164, 174, 189);
        public TrayMenuRenderer() { RoundedEdges = false; }
        static bool Contrast { get { return SystemInformation.HighContrast; } }
        static int Px(Graphics g, float value) { return Math.Max(1, (int)Math.Round(value * g.DpiX / 96)); }
        internal static GraphicsPath Outline(ToolStrip menu, Graphics g, int padding=0) {
            var bounds = new Rectangle(0, 0, menu.Width-1, menu.Height-1);
            bounds.Inflate(padding, padding);
            return Round(bounds, Px(g, 8));
        }
        public static GraphicsPath Round(Rectangle r, int radius) {
            var path = new GraphicsPath();
            int d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d < 2) { path.AddRectangle(r); return path; }
            path.AddArc(r.Left, r.Top, d, d, 180, 90);
            path.AddArc(r.Right-d, r.Top, d, d, 270, 90);
            path.AddArc(r.Right-d, r.Bottom-d, d, d, 0, 90);
            path.AddArc(r.Left, r.Bottom-d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) {
            e.Graphics.Clear(Contrast ? SystemColors.Menu : Surface);
        }
        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }
        void ClearRow(ToolStripItemRenderEventArgs e) {
            using (var brush = new SolidBrush(Contrast ? SystemColors.Menu : Surface)) {
                e.Graphics.FillRectangle(brush, new Rectangle(Point.Empty, e.Item.Size));
            }
        }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e) {
            // Repaint unselected rows too, removing any previous hover fill.
            ClearRow(e);
            if (!e.Item.Enabled || !e.Item.Selected) return;
            int inset = Px(e.Graphics, 6);
            var bounds = new Rectangle(inset, 1, e.Item.Width-inset*2, e.Item.Height-2);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Round(bounds, Px(e.Graphics, 5)))
            using (var brush = new SolidBrush(Contrast ? SystemColors.Highlight : Hover)) {
                e.Graphics.FillPath(brush, path);
            }
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) {
            if (Contrast) e.TextColor = !e.Item.Enabled ? SystemColors.GrayText : e.Item.Selected ? SystemColors.HighlightText : SystemColors.MenuText;
            else e.TextColor = !e.Item.Enabled ? Muted : Text;
            // The stock text rectangle is based on the compact native row
            // metrics, not our taller rows. Center against the actual row.
            int inset = Px(e.Graphics, 18);
            var popup = e.ToolStrip as TrayPopupMenu;
            int iconSpace = popup != null && popup.ShowActionIcons ? Px(e.Graphics, 26) : 0;
            if (iconSpace > 0) DrawGlyph(e.Graphics, e.Item, inset, e.TextColor);
            var submenu = e.Item as ToolStripDropDownItem;
            int arrowSpace = submenu != null && submenu.HasDropDownItems ? Px(e.Graphics, 14) : 0;
            var bounds = new Rectangle(inset+iconSpace, 0, Math.Max(1, e.Item.Width-inset*2-arrowSpace-iconSpace), e.Item.Height);
            TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, bounds, e.TextColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }
        const float GlyphStroke = 1.5f;
        static void DrawGlyph(Graphics g,ToolStripItem item,int left,Color color) {
            ButtonIcon icon;
            string status=null;
            switch(item.Name) {
                case "Displays": icon=ButtonIcon.Monitor; break;
                case "RefreshDisplays": icon=ButtonIcon.Refresh; break;
                case "AppSettings": icon=ButtonIcon.Settings; break;
                case "AvailableUpdate": icon=ButtonIcon.Download; break;
                case "About": icon=ButtonIcon.About; break;
                case "ExitAction": icon=ButtonIcon.Exit; break;
                case "AutoHdrPreference":
                    icon=((ToolStripMenuItem)item).Checked?ButtonIcon.Pause:ButtonIcon.Play;
                    break;
                case "HdrAction":
                    string action=item.Tag as string ?? item.Text;
                    icon=action=="On" || action=="Enable HDR" ? ButtonIcon.EnableHdr : ButtonIcon.DisableHdr;
                    break;
                case "HdrStatus":
                    status=item.Tag as string ?? item.Text;
                    var row=item as TrayStatusItem;
                    string decision=row==null?null:row.AutomationDecision;
                    if(status=="HDR: Unavailable" || status=="HDR: Temporarily unreadable") icon=ButtonIcon.Unavailable;
                    else if(String.IsNullOrEmpty(decision)) icon=ButtonIcon.Status;
                    else if(decision=="Automatic HDR is paused") icon=ButtonIcon.Pause;
                    else if(decision=="Automatic HDR: idle" || decision.StartsWith("Enabled for ",StringComparison.Ordinal)) icon=ButtonIcon.Play;
                    else icon=ButtonIcon.Waiting;
                    break;
                default: return;
            }
            int side=Px(g,16);
            bool selected=item.Selected && item.Enabled;
            Color background=Contrast?(selected?SystemColors.Highlight:SystemColors.Menu):(selected?Hover:Surface);
            // Informational rows are intentionally non-selectable, but still show full-color status.
            bool muted=!item.Enabled && !(item is TrayStatusItem);
            UiIcons.Draw(g,icon,left,(item.Height-side)/2,side,Contrast || muted?color:Color.Empty,background,status);
        }
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e) {
            int inset = Px(e.Graphics, 12);
            using (var pen = new Pen(Contrast ? SystemColors.GrayText : Border)) {
                e.Graphics.DrawLine(pen, inset, e.Item.Height/2, e.Item.Width-inset, e.Item.Height/2);
            }
        }
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) {
            Color color = Contrast ? (e.Item.Selected ? SystemColors.HighlightText : SystemColors.MenuText) : Muted;
            int x = e.Direction == ArrowDirection.Left ? Px(e.Graphics, 14) : e.Item.Width-Px(e.Graphics, 14);
            int y = e.Item.Height/2;
            int delta = Px(e.Graphics, 3);
            int tip = e.Direction == ArrowDirection.Left ? -delta : delta;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(color, GlyphStroke * e.Graphics.DpiX / 96f)) {
                pen.StartCap = pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                e.Graphics.DrawLines(pen, new Point[] { new Point(x,y-delta), new Point(x+tip,y), new Point(x,y+delta) });
            }
        }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Outline(e.ToolStrip, e.Graphics))
            using (var pen = new Pen(Contrast ? SystemColors.WindowText : Border)) {
                e.Graphics.DrawPath(pen, path);
            }
        }
    }

    public static class TrayMenuTheme {
        internal static void ApplyCorners(ToolStripDropDown menu) {
            EventHandler update = delegate {
                if (menu.Width <= 0 || menu.Height <= 0) return;
                using (var g = menu.CreateGraphics())
                // Leave room for the antialiased stroke around all four corners.
                using (var path = TrayMenuRenderer.Outline(menu, g, padding:1)) {
                    var old = menu.Region;
                    var region = SystemInformation.HighContrast ? null : new Region(path);
                    if (region != null) region.Intersect(menu.ClientRectangle);
                    menu.Region = region;
                    if (old != null) old.Dispose();
                }
            };
            menu.SizeChanged += update;
            menu.Opening += delegate { update(menu,EventArgs.Empty); };
            update(menu,EventArgs.Empty);
        }
        public static void Apply(ToolStripDropDown menu, Font font) {
            float scale;
            using (var g = menu.CreateGraphics()) { scale = g.DpiX / 96f; }
            int edge = (int)Math.Round(6 * scale);
            menu.Renderer = new TrayMenuRenderer();
            menu.Font = font;
            menu.BackColor = SystemInformation.HighContrast ? SystemColors.Menu : Color.FromArgb(32, 34, 39);
            menu.ForeColor = SystemColors.MenuText;
            menu.MinimumSize = new Size((int)Math.Round(240 * scale), 0);
            var dropdown = menu as ToolStripDropDownMenu;
            if (dropdown != null) { dropdown.ShowImageMargin = false; dropdown.ShowCheckMargin = false; }
            // Native menu layout recalculates narrow item widths when a popup
            // opens. A vertical flow preserves equal full-width rows instead.
            menu.LayoutStyle = ToolStripLayoutStyle.Flow;
            menu.AutoSize = false;
            var flow = (FlowLayoutSettings)menu.LayoutSettings;
            flow.FlowDirection = FlowDirection.TopDown;
            flow.WrapContents = false;
            var popup = menu as TrayPopupMenu;
            if (popup != null) popup.SetSurfacePadding(new Padding(edge));
            else menu.Padding = new Padding(edge);
            bool layingOut = false;
            menu.Layout += delegate {
                if (layingOut) return;
                layingOut = true;
                try {
                    int width = (int)Math.Round(240 * scale);
                    foreach (ToolStripItem item in menu.Items) {
                        if (!(item is ToolStripSeparator)) {
                            width = Math.Max(width, TextRenderer.MeasureText(item.Text, item.Font).Width + edge*10 + (popup != null && popup.ShowActionIcons ? (int)Math.Round(26*scale) : 0));
                        }
                    }
                    menu.MinimumSize = new Size(width, 0);
                    int totalHeight = menu.Padding.Vertical;
                    foreach (ToolStripItem item in menu.Items) {
                        int height = item is ToolStripSeparator ? edge*2 : Math.Max((int)Math.Round(34*scale), item.Font.Height + (int)Math.Round(16*scale));
                        item.Padding = Padding.Empty;
                        item.Margin = Padding.Empty;
                        item.AutoSize = false;
                        // ToolStripMenuItem anchors at x=0 even with popup
                        // padding; reserve the horizontal inset in rendering.
                        item.Size = new Size(width, height);
                        if (item.Available) totalHeight += height;
                    }
                    menu.Size = new Size(width, totalHeight);
                } finally { layingOut = false; }
            };
            ApplyCorners(menu);
            menu.PerformLayout();
        }
    }
}

namespace LocalHdrMenu {
    using System;
    using System.Windows;
    using System.Windows.Automation;
    using System.Windows.Automation.Provider;
    using System.Windows.Forms;
    using GameList = GameListsForm.GameListView;

    // Enumerate only visible rows. A client that needs an offscreen game can
    // find it by name or selection and realize it without walking every cell.
    internal sealed class GameListAutomation : IRawElementProviderFragmentRoot, IItemContainerProvider, IScrollProvider, ISelectionProvider {
        readonly GameList list;
        readonly IntPtr handle;
        internal GameListAutomation(GameList list) { this.list=list; handle=list.Handle; }
        T Read<T>(Func<T> read) {
            if(list.IsDisposed || !list.IsHandleCreated) throw new ElementNotAvailableException();
            if(list.InvokeRequired) return (T)list.Invoke(new Func<T>(()=>Read(read)));
            if(list.Handle!=handle) throw new ElementNotAvailableException();
            return read();
        }
        void Change(Action change) {
            Read(delegate {
                if(!list.Visible) throw new ElementNotAvailableException();
                if(!list.Enabled) throw new ElementNotEnabledException();
                change(); return true;
            });
        }
        int Count { get { return list.VirtualListSize; } }
        int Top { get { return Count==0 ? 0 : (list.TopItem==null ? 0 : list.TopItem.Index); } }
        int Page { get { return Math.Max(1,list.RowsPerViewport); } }
        int Last { get { return Math.Min(Count-1,Top+Page-1); } }
        int lastTop=-1,lastCount=-1,lastPage=-1;
        internal void ViewChanged(bool refresh) {
            if(!list.IsHandleCreated || !list.Visible || !AutomationInteropProvider.ClientsAreListening) return;
            int top=Top,count=Count,page=Page;
            if(!refresh && lastTop==top && lastCount==count && lastPage==page) return;
            lastTop=top; lastCount=count; lastPage=page;
            AutomationInteropProvider.RaiseStructureChangedEvent(this,new StructureChangedEventArgs(StructureChangeType.ChildrenInvalidated,new int[0]));
        }
        internal void SelectionChanged() {
            if(!list.IsHandleCreated || !AutomationInteropProvider.ClientsAreListening || list.SelectedIndices.Count!=1) return;
            var entry=At(list.SelectedIndices[0]);
            if(entry!=null) AutomationInteropProvider.RaiseAutomationEvent(SelectionItemPatternIdentifiers.ElementSelectedEvent,entry,new AutomationEventArgs(SelectionItemPatternIdentifiers.ElementSelectedEvent));
        }
        Entry At(int index) { return index<0 || index>=Count ? null : new Entry(this,index,list.Games[index].Executable); }
        public ProviderOptions ProviderOptions { get { return ProviderOptions.ServerSideProvider; } }
        public IRawElementProviderSimple HostRawElementProvider { get { return Read(()=>AutomationInteropProvider.HostProviderFromHandle(list.Handle)); } }
        public object GetPatternProvider(int id) {
            return id==ScrollPatternIdentifiers.Pattern.Id || id==SelectionPatternIdentifiers.Pattern.Id || id==ItemContainerPatternIdentifiers.Pattern.Id ? this : null;
        }
        public object GetPropertyValue(int id) {
            if(id==AutomationElementIdentifiers.ControlTypeProperty.Id) return ControlType.List.Id;
            if(id==AutomationElementIdentifiers.NameProperty.Id) return list.AccessibleName;
            if(id==AutomationElementIdentifiers.HelpTextProperty.Id) return list.AccessibleDescription;
            return null;
        }
        public IRawElementProviderFragmentRoot FragmentRoot { get { return this; } }
        public Rect BoundingRectangle { get { return Read(()=>Bounds(list.RectangleToScreen(list.ClientRectangle))); } }
        static Rect Bounds(System.Drawing.Rectangle rectangle) {
            return rectangle.IsEmpty ? Rect.Empty : new Rect(rectangle.X,rectangle.Y,rectangle.Width,rectangle.Height);
        }
        public IRawElementProviderSimple[] GetEmbeddedFragmentRoots() { return null; }
        public int[] GetRuntimeId() { return null; }
        public IRawElementProviderFragment Navigate(NavigateDirection direction) {
            return Read(()=>direction==NavigateDirection.FirstChild ? At(Top) : direction==NavigateDirection.LastChild ? At(Last) : null);
        }
        public void SetFocus() { Change(()=>list.Focus()); }
        public IRawElementProviderFragment ElementProviderFromPoint(double x,double y) {
            return Read<IRawElementProviderFragment>(delegate {
                var point=list.PointToClient(new System.Drawing.Point((int)x,(int)y));
                var item=list.GetItemAt(point.X,point.Y);
                return item==null ? (IRawElementProviderFragment)this : At(item.Index);
            });
        }
        public IRawElementProviderFragment GetFocus() {
            return Read<IRawElementProviderFragment>(()=>!list.Focused ? null : list.FocusedItem==null ? (IRawElementProviderFragment)this : At(list.FocusedItem.Index));
        }
        public IRawElementProviderSimple FindItemByProperty(IRawElementProviderSimple startAfter,int propertyId,object value) {
            return Read(delegate {
                var previous=startAfter as Entry;
                if(startAfter!=null && (previous==null || previous.Owner!=this)) throw new ArgumentException("Unknown starting game.");
                int start=previous==null ? 0 : previous.Index+1;
                for(int i=start;i<Count;i++) {
                    if(propertyId==0) return At(i);
                    object actual;
                    if(propertyId==AutomationElementIdentifiers.NameProperty.Id || propertyId==AutomationElementIdentifiers.AutomationIdProperty.Id) actual=list.Games[i].Executable;
                    else if(propertyId==SelectionItemPatternIdentifiers.IsSelectedProperty.Id) actual=list.SelectedIndices.Contains(i);
                    else if(propertyId==AutomationElementIdentifiers.ControlTypeProperty.Id) actual=ControlType.ListItem.Id;
                    else throw new ArgumentException("Unsupported game property.");
                    if(Equals(actual,value)) return At(i);
                }
                return null;
            });
        }
        public bool CanSelectMultiple { get { return false; } }
        public bool IsSelectionRequired { get { return false; } }
        public IRawElementProviderSimple[] GetSelection() { return Read(()=>list.SelectedIndices.Count==0 ? new IRawElementProviderSimple[0] : new IRawElementProviderSimple[]{At(list.SelectedIndices[0])}); }
        public bool HorizontallyScrollable { get { return false; } }
        public double HorizontalScrollPercent { get { return ScrollPatternIdentifiers.NoScroll; } }
        public double HorizontalViewSize { get { return 100; } }
        public bool VerticallyScrollable { get { return Read(()=>Count>Page); } }
        public double VerticalScrollPercent { get { return Read(()=>Count<=Page ? ScrollPatternIdentifiers.NoScroll : Math.Min(100,100.0*Top/(Count-Page))); } }
        public double VerticalViewSize { get { return Read(()=>Count==0 ? 100 : Math.Min(100,100.0*Page/Count)); } }
        void GoTo(int top) { if(Count>0) list.TopItem=list.Items[Math.Max(0,Math.Min(top,Count-Page))]; }
        public void Scroll(ScrollAmount horizontalAmount,ScrollAmount verticalAmount) {
            if(horizontalAmount!=ScrollAmount.NoAmount) throw new InvalidOperationException();
            Change(delegate {
                switch(verticalAmount) {
                    case ScrollAmount.LargeIncrement: GoTo(Top+Page); break;
                    case ScrollAmount.SmallIncrement: GoTo(Top+1); break;
                    case ScrollAmount.LargeDecrement: GoTo(Top-Page); break;
                    case ScrollAmount.SmallDecrement: GoTo(Top-1); break;
                }
            });
        }
        public void SetScrollPercent(double horizontalPercent,double verticalPercent) {
            if(horizontalPercent!=ScrollPatternIdentifiers.NoScroll) throw new InvalidOperationException();
            if(verticalPercent==ScrollPatternIdentifiers.NoScroll) return;
            if(!(verticalPercent>=0 && verticalPercent<=100)) throw new ArgumentOutOfRangeException("verticalPercent");
            Change(()=>GoTo((int)Math.Round((Count-Page)*verticalPercent/100)));
        }

        sealed class Entry : IRawElementProviderFragment, ISelectionItemProvider, IToggleProvider, IInvokeProvider, IScrollItemProvider, IVirtualizedItemProvider {
            internal readonly GameListAutomation Owner;
            readonly string executable;
            int index;
            GameList List { get { return Owner.list; } }
            internal Entry(GameListAutomation owner,int index,string executable) { Owner=owner; this.index=index; this.executable=executable; }
            internal int Index { get {
                if(index<Owner.Count && index>=0 && List.Games[index].Executable==executable) return index;
                index=List.Games.FindIndex(game=>game.Executable==executable);
                if(index<0 || index>=Owner.Count) throw new ElementNotAvailableException();
                return index;
            } }
            public ProviderOptions ProviderOptions { get { return ProviderOptions.ServerSideProvider; } }
            public IRawElementProviderSimple HostRawElementProvider { get { return null; } }
            public object GetPatternProvider(int id) {
                return id==SelectionItemPatternIdentifiers.Pattern.Id || id==TogglePatternIdentifiers.Pattern.Id || id==InvokePatternIdentifiers.Pattern.Id ||
                    id==ScrollItemPatternIdentifiers.Pattern.Id || id==VirtualizedItemPatternIdentifiers.Pattern.Id ? this : null;
            }
            public object GetPropertyValue(int id) {
                if(id==AutomationElementIdentifiers.ControlTypeProperty.Id) return ControlType.ListItem.Id;
                if(id==AutomationElementIdentifiers.NameProperty.Id || id==AutomationElementIdentifiers.AutomationIdProperty.Id) return executable;
                if(id==AutomationElementIdentifiers.IsKeyboardFocusableProperty.Id || id==AutomationElementIdentifiers.IsControlElementProperty.Id || id==AutomationElementIdentifiers.IsContentElementProperty.Id) return true;
                if(id==AutomationElementIdentifiers.IsEnabledProperty.Id) return Owner.Read(()=>List.Enabled);
                if(id==AutomationElementIdentifiers.HasKeyboardFocusProperty.Id) return Owner.Read(()=>List.Focused && List.FocusedItem!=null && List.FocusedItem.Index==Index);
                if(id==AutomationElementIdentifiers.IsOffscreenProperty.Id) return BoundingRectangle.IsEmpty;
                if(id==AutomationElementIdentifiers.ItemStatusProperty.Id) return Owner.Read(()=>List.Games[Index].Status);
                if(id==AutomationElementIdentifiers.HelpTextProperty.Id) return Owner.Read(()=>List.Games[Index].Detected);
                return null;
            }
            public IRawElementProviderFragmentRoot FragmentRoot { get { return Owner; } }
            public Rect BoundingRectangle { get { return Owner.Read(delegate {
                int at=Index;
                if(!List.Visible || at<Owner.Top || at>Owner.Last) return Rect.Empty;
                return Bounds(List.RectangleToScreen(List.GetItemRect(at)));
            }); } }
            public int[] GetRuntimeId() {
                // The executable identifies the same row after sorting or refreshing.
                var id=new int[executable.Length+1]; id[0]=AutomationInteropProvider.AppendRuntimeId;
                for(int i=0;i<executable.Length;i++) id[i+1]=executable[i];
                return id;
            }
            public IRawElementProviderSimple[] GetEmbeddedFragmentRoots() { return null; }
            public IRawElementProviderFragment Navigate(NavigateDirection direction) {
                if(direction==NavigateDirection.Parent) return Owner;
                return Owner.Read(delegate {
                    int at=Index;
                    if(direction==NavigateDirection.NextSibling && at>=Owner.Top && at<Owner.Last) return Owner.At(at+1);
                    if(direction==NavigateDirection.PreviousSibling && at>Owner.Top && at<=Owner.Last) return Owner.At(at-1);
                    return null;
                });
            }
            public bool IsSelected { get { return Owner.Read(()=>List.SelectedIndices.Contains(Index)); } }
            public IRawElementProviderSimple SelectionContainer { get { return Owner; } }
            public void Select() { Owner.Change(delegate { var item=List.Items[Index]; item.Selected=item.Focused=true; }); }
            public void AddToSelection() {
                Owner.Change(delegate { if(List.SelectedIndices.Count!=0 && !IsSelected) throw new InvalidOperationException(); Select(); });
            }
            public void RemoveFromSelection() { Owner.Change(()=>List.Items[Index].Selected=false); }
            public ToggleState ToggleState { get { return Owner.Read(()=>List.Games[Index].Enabled ? ToggleState.On : ToggleState.Off); } }
            public void Toggle() {
                Owner.Change(delegate {
                    var before=ToggleState;
                    Select(); List.Toggle(List.Items[Index]);
                    var after=ToggleState;
                    if(before!=after && AutomationInteropProvider.ClientsAreListening)
                        AutomationInteropProvider.RaiseAutomationPropertyChangedEvent(this,new AutomationPropertyChangedEventArgs(TogglePatternIdentifiers.ToggleStateProperty,before,after));
                });
            }
            public void Invoke() { Owner.Change(delegate { Select(); List.ActivateGame(); }); }
            public void Realize() { Owner.Change(()=>List.EnsureVisible(Index)); }
            public void ScrollIntoView() { Realize(); }
            public void SetFocus() { Owner.Change(delegate { Realize(); Select(); List.Focus(); }); }
        }
    }
}
