using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Collections.Generic;

namespace SwitchLink {
    internal static class Theme {
        internal static readonly Color Ink = Color.FromArgb(22,29,39), Muted = Color.FromArgb(86,97,111),
            Paper = Color.FromArgb(241,244,246), Key = Color.FromArgb(229,234,240),
            Lime = Color.FromArgb(192,244,99), Blue = Color.FromArgb(157,219,251);
        internal static Font Face(float size, bool bold) {
            return new Font(bold ? "Segoe UI Semibold" : "Segoe UI",size,FontStyle.Regular,GraphicsUnit.Pixel);
        }
        internal static void Box(Graphics g, Color color, int x, int y, int w, int h, int r) {
            int d = r * 2;
            using (var p = new GraphicsPath())
            using (var b = new SolidBrush(color)) {
                p.AddArc(x,y,d,d,180,90); p.AddArc(x+w-d,y,d,d,270,90);
                p.AddArc(x+w-d,y+h-d,d,d,0,90); p.AddArc(x,y+h-d,d,d,90,90);
                p.CloseFigure(); g.FillPath(b,p);
            }
        }
        internal static void Caption(Graphics g, string s, Rectangle rect, float size, Color color, bool bold) {
            using (var f = Face(size,bold)) TextRenderer.DrawText(g,s,f,rect,color,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak);
        }
    }

    internal sealed class PadKey : Button {
        internal Color Fill;
        bool hovering, down;
        public PadKey(string text, Color fill, int w, int h, int font) {
            Text = text; Fill = fill; Size = new Size(w,h); Font = Theme.Face(font,true);
            FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand; DoubleBuffered = true; UseVisualStyleBackColor = false;
            MouseEnter += delegate { hovering = true; Invalidate(); };
            MouseLeave += delegate { hovering = down = false; Invalidate(); };
            MouseDown += delegate { down = true; Invalidate(); };
            MouseUp += delegate { down = false; Invalidate(); };
        }
        protected override void OnPaint(PaintEventArgs e) {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Parent.BackColor);
            Color bg = !Enabled ? Theme.Paper : down ? Theme.Blue : hovering ? ControlPaint.Dark(Fill,.07f) : Fill;
            Theme.Box(g,bg,0,0,Width-1,Height-1,Width == Height ? (Height-1)/2 : 10);
            TextRenderer.DrawText(g,Text,Font,ClientRectangle,!Enabled ? Theme.Muted : Fill == Theme.Ink && !down ? Color.White : Theme.Ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,new Rectangle(7,7,Width-14,Height-14));
        }
    }

    internal sealed class MonitorPanel : Panel {
        public Bitmap Frame;
        public string Title = "Подключи Switch по USB", Hint = "Для 4IFIR понадобится модуль usb-botbase";
        public MonitorPanel() { DoubleBuffered = true; BackColor = Theme.Paper; }
        protected override void OnPaint(PaintEventArgs e) {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            Theme.Box(g,Theme.Ink,0,0,Width-1,Height-1,18);
            if (Frame != null) {
                float scale = Math.Min((float)Width/Frame.Width,(float)Height/Frame.Height);
                int w = (int)(Frame.Width*scale), h = (int)(Frame.Height*scale);
                g.DrawImage(Frame,(Width-w)/2,(Height-h)/2,w,h); return;
            }
            int cx = Width/2, y = Height/2 - 77;
            Theme.Box(g,Theme.Blue,cx-68,y,32,68,15);
            Theme.Box(g,Theme.Lime,cx+36,y,32,68,15);
            Theme.Box(g,Color.FromArgb(56,68,82),cx-45,y,90,68,4);
            Theme.Box(g,Theme.Ink,cx-39,y+6,78,56,3);
            g.FillEllipse(Brushes.Black,cx-61,y+12,10,10);
            g.FillEllipse(Brushes.Black,cx+51,y+41,10,10);
            for (int i=0;i<4;i++) {
                int dx = new[]{-5,0,5,0}[i], dy = new[]{0,5,0,-5}[i];
                g.FillEllipse(Brushes.Black,cx-58+dx,y+44+dy,4,4);
                g.FillEllipse(Brushes.Black,cx+54+dx,y+15+dy,4,4);
            }
            using (var pen = new Pen(Theme.Lime,3)) {
                g.DrawLine(pen,cx-4,y+21,cx-4,y+29); g.DrawLine(pen,cx+4,y+21,cx+4,y+29);
                g.DrawLine(pen,cx,y+36,cx,y+47);
            }
            Theme.Box(g,Theme.Lime,cx-9,y+28,18,11,4);
            Theme.Caption(g,Title,new Rectangle(8,y+91,Width-16,32),21,Color.White,true);
            Theme.Caption(g,Hint,new Rectangle(12,y+126,Width-24,42),14,Color.FromArgb(189,201,216),false);
        }
        internal void ReplaceFrame(Bitmap frame) {
            if (Frame != null) Frame.Dispose(); Frame = frame; Invalidate();
        }
        protected override void Dispose(bool disposing) {
            if (disposing && Frame != null) Frame.Dispose();
            base.Dispose(disposing);
        }
    }

    internal class Window : Form {
        readonly MonitorPanel screen = new MonitorPanel();
        readonly Label state, note, stamp;
        readonly PadKey check, shot, save, session, run, read;
        readonly TextBox script;
        readonly Panel pad;
        readonly Dictionary<Keys,string> shortcuts = new Dictionary<Keys,string> {
            {Keys.Up,"DUP"},{Keys.Down,"DDOWN"},{Keys.Left,"DLEFT"},{Keys.Right,"DRIGHT"},
            {Keys.A,"A"},{Keys.B,"B"},{Keys.X,"X"},{Keys.Y,"Y"},{Keys.L,"L"},{Keys.R,"R"}
        };
        bool connected, busy;
        byte[] image;
        static Label LabelAt(Control parent, string text, int x,int y,int w,int h,int size,bool bold,Color color) {
            var l = new Label {Text=text, Location=new Point(x,y), Size=new Size(w,h), ForeColor=color,
                Font=Theme.Face(size,bold), TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false};
            parent.Controls.Add(l); return l;
        }
        static PadKey KeyAt(Control parent, string name, int x, int y, int w, int h, Color fill, Action act, int size=14) {
            var k = new PadKey(name,fill,w,h,size) {Location=new Point(x,y)};
            k.Click += delegate { act(); }; parent.Controls.Add(k); return k;
        }
        void Tap(string name, string command, int x, int y, int w,int h, Color fill, int size=15) {
            var btn = KeyAt(pad,name,x,y,w,h,fill,()=>Send("tap",command),size);
            btn.AccessibleName = command;
        }
        internal Window() {
            Text = "Switch Link 2.1  •  USB"; BackColor = Theme.Paper; Font=Theme.Face(14,false);
            ClientSize = new Size(948,610); FormBorderStyle=FormBorderStyle.FixedSingle;
            MaximizeBox=false; StartPosition=FormStartPosition.CenterScreen; DoubleBuffered=true;
            AutoScaleMode=AutoScaleMode.None;
            LabelAt(this,"Switch Link",24,12,175,46,29,true,Theme.Ink);
            state=LabelAt(this,"Нет связи",206,20,210,36,14,true,Theme.Muted);
            session=KeyAt(this,"Начать сеанс",420,20,160,38,Theme.Key,()=>Request(Bridge.Active ? "stop":"start"));
            KeyAt(this,"Настройка 4IFIR",592,20,158,38,Theme.Key,Guide);
            check=KeyAt(this,"Проверить USB",762,20,162,38,Theme.Ink,()=>Request("status"));
            LabelAt(this,"Экран консоли",24,76,250,27,17,true,Theme.Ink);
            stamp=LabelAt(this,"Снимок по запросу",276,76,276,27,13,false,Theme.Muted);
            stamp.TextAlign=ContentAlignment.MiddleRight;
            screen.SetBounds(24,113,528,297); Controls.Add(screen);
            shot=KeyAt(this,"Получить кадр",24,425,190,44,Theme.Lime,()=>Request("shot"),15);
            read=KeyAt(this,"Текст кадра",226,425,142,44,Theme.Key,()=>Request("text"));
            save=KeyAt(this,"Сохранить JPEG",380,425,172,44,Theme.Key,Save);
            pad = new Panel {BackColor=Color.White, Bounds=new Rectangle(576,80,348,389)}; Controls.Add(pad);
            LabelAt(pad,"Контроллер",20,10,176,35,18,true,Theme.Ink);
            KeyAt(pad,"Отключить",218,12,112,32,Theme.Paper,()=>Send("detach"),13);
            string[] top = {"ZL","L","R","ZR"};
            for (int i=0;i<4;i++) Tap(top[i],top[i],18+80*i,57,72,35,Theme.Key);
            Tap("↑","DUP",68,109,44,44,Theme.Key,21);
            Tap("←","DLEFT",20,157,44,44,Theme.Key,21);
            Tap("→","DRIGHT",116,157,44,44,Theme.Key,21);
            Tap("↓","DDOWN",68,205,44,44,Theme.Key,21);
            Tap("X","X",236,109,44,44,Theme.Key,17);
            Tap("Y","Y",188,157,44,44,Theme.Key,17);
            Tap("A","A",284,157,44,44,Theme.Lime,17);
            Tap("B","B",236,205,44,44,Theme.Blue,17);
            Tap("−","MINUS",18,263,60,35,Theme.Key,20);
            Tap("HOME","HOME",86,263,82,35,Theme.Key,13);
            Tap("Снимок","CAPTURE",176,263,86,35,Theme.Key,13);
            Tap("+","PLUS",270,263,60,35,Theme.Key,20);
            LabelAt(pad,"Левый стик",18,305,150,28,13,true,Theme.Muted);
            LabelAt(pad,"Правый стик",180,305,150,28,13,true,Theme.Muted);
            for(int i=0;i<2;i++) {
                string side=i==0?"left":"right";
                for(int j=0;j<4;j++) {
                    int d=j; string x=new[]{"-30000","0","0","30000"}[d], y=new[]{"0","30000","-30000","0"}[d];
                    KeyAt(pad,new[]{"←","↑","↓","→"}[d],18+i*162+d*38,335,35,36,Theme.Paper,
                        ()=>Send("stick",side,x,y,"220"),17).AccessibleName=side+" "+d;
                }
            }
            LabelAt(this,"Макрос",24,487,82,38,15,true,Theme.Ink);
            script=new TextBox {Bounds=new Rectangle(109,494,629,30),Font=Theme.Face(16,false),
                AccessibleName="Шаги макроса через точку с запятой",MaxLength=2048,Text="wait stable"};
            Controls.Add(script);
            run=KeyAt(this,"Выполнить",750,487,174,38,Theme.Ink,()=>Request("macro",script.Text));
            note=LabelAt(this,"Нажми «Проверить USB» для подключения к usb-botbase.",24,535,900,65,14,false,Theme.Muted);
            UpdateKeys();
            Shown += delegate {
                try { note.Text=Devices.Diagnose(Devices.Present()) ?? "Найден USB 057E:3000. Закрой другие USB-приложения и нажми «Проверить USB»."; }
                catch(Exception ex) { note.Text=ex.Message; }
            };
            FormClosing += (s,e)=> { if(busy) { e.Cancel=true; note.Text="Дождись завершения команды."; } };
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys key) {
            string cmd;
            if (!script.Focused && connected && shortcuts.TryGetValue(key,out cmd)) {
                if (!busy && (msg.LParam.ToInt64() & 0x40000000)==0) Send("tap",cmd);
                return true;
            }
            return base.ProcessCmdKey(ref msg,key);
        }
        void UpdateKeys() {
            check.Enabled=session.Enabled=!busy; shot.Enabled=run.Enabled=pad.Enabled=connected&&!busy;
            session.Text=Bridge.Active ? "Завершить сеанс" : "Начать сеанс";
            read.Enabled=save.Enabled=image!=null&&!busy;
            script.ReadOnly=busy;
            state.ForeColor=connected ? Color.FromArgb(25,112,77) : Theme.Muted;
        }
        void Send(params string[] args) { Request(args); }
        async void Request(params string[] args) {
            if (busy) return;
            string op=args[0];
            busy=true; UpdateKeys();
            note.Text=op=="text" ? "Чтение текста с показанного кадра…" : "Обмен данными по USB…";
            try {
                if(op=="text") {
                    note.Text=await Task.Run(()=>Vision.ReadText(image));
                    if(note.Text=="") note.Text="Текст не найден.";
                    return;
                }
                var result=await Task.Run(()=>{
                    if(op=="start") {
                        var started=Bridge.Start();
                        if(started.Code!=0) return started;
                        return Bridge.Call("status");
                    }
                    return Bridge.Call(args);
                });
                if(result.Code!=0) throw new InvalidOperationException(result.Message);
                connected=op!="stop";
                state.Text=connected ? "USB   •   usb-botbase "+result.Version : "Сеанс завершён";
                if(op=="shot") {
                    byte[] jpg=result.Image;
                    using(var s=new MemoryStream(jpg))
                    using(var original=new Bitmap(s)) screen.ReplaceFrame(new Bitmap(original));
                    image=jpg;
                    stamp.Text="Кадр в "+DateTime.Now.ToString("HH:mm:ss");
                    note.Text=await Task.Run(()=>Session.Inspect(new Frame(jpg),new[]{"state"}).Message);
                } else if(op=="macro") {
                    note.Text=result.Message;
                    if(image!=null) stamp.Text="Предыдущий кадр";
                } else if(op=="stop") note.Text="USB освобождён. Сеанс завершён.";
                else if(op!="status" && op!="start") {
                    if(image!=null) stamp.Text="Предыдущий кадр";
                    note.Text=op=="detach" ?
                    "Отправлена команда отключения геймпада. Новое нажатие подключит его снова." :
                    "Команда отправлена. Для проверки результата нажми «Получить кадр».";
                }
                else note.Text="Управление с клавиатуры — стрелки, A, B, X, Y, L и R. Стики отклоняются на 220 мс.";
            } catch(Exception ex) {
                if(op!="text" && op!="macro" && op!="shot") { connected=false; state.Text="Проверь USB"; }
                note.Text=ex.Message;
                if(image!=null) stamp.Text="Последний кадр • не обновлён";
            } finally {
                screen.Title=connected?"Консоль на связи":"Подключи Switch по USB";
                screen.Hint=connected?"Нажми «Получить кадр», чтобы увидеть экран":"Для 4IFIR понадобится модуль usb-botbase";
                screen.Invalidate(); busy=false; UpdateKeys();
            }
        }
        void Save() {
            using(var d=new SaveFileDialog { Filter="JPEG|*.jpg",FileName="Switch-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".jpg",
                OverwritePrompt=false, Title="Сохранить в новый файл" }) {
                if(d.ShowDialog()!=DialogResult.OK) return;
                try { note.Text="Сохранено в "+Controller.Save(image,d.FileName); }
                catch(Exception ex) { note.Text=ex.Message; }
            }
        }
        void Guide() {
            using(var form=new Form { Text="Настройка 4IFIR",ClientSize=new Size(650,492),BackColor=Theme.Paper,
                FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,StartPosition=FormStartPosition.CenterParent}) {
                LabelAt(form,"Подключение через USB",24,15,600,42,24,true,Theme.Ink);
                LabelAt(form,"1. Проверь версию системы и совместимость usb-botbase от Koi-3088. Сделай резервную копию microSD. Если модуль уже есть, сначала проверь его режим.",24,65,600,68,15,false,Theme.Ink);
                LabelAt(form,@"2. При необходимости распакуй модуль на microSD, сохраняя структуру папок. В atmosphere\contents\430000000000000B\config.cfg должно быть usb. Не заменяй существующие модули без проверки.",24,136,600,85,15,false,Theme.Ink);
                LabelAt(form,"3. Перезагрузи 4IFIR, закрой DBI и другие USB-приложения. Подключи включённую консоль кабелем передачи данных прямо к ПК, без дока.",24,230,600,62,15,false,Theme.Ink);
                LabelAt(form,"4. Нажми «Проверить USB». Если нужен драйвер, в Zadig выбери Options → List All Devices и libusbK только для Nintendo Switch с ID 057E:3000 при запущенном модуле. Не меняй MTP, APX или другие устройства.",24,302,600,86,15,false,Theme.Ink);
                KeyAt(form,"Проверить microSD",24,415,175,44,Theme.Ink,CheckCard);
                string folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"SD-ready\atmosphere\contents");
                if(Directory.Exists(Path.Combine(folder,"430000000000000B")))
                    KeyAt(form,"Папка модуля",210,415,166,44,Theme.Key,()=>Open(folder));
                else KeyAt(form,"Релизы модуля ↗",210,415,166,44,Theme.Key,()=>Open("https://github.com/Koi-3088/usb-botbase/releases/tag/v2.5"));
                KeyAt(form,"Zadig ↗",387,415,106,44,Theme.Key,()=>Open("https://zadig.akeo.ie/"));
                KeyAt(form,"Готово",503,415,123,44,Theme.Lime,form.Close);
                form.ShowDialog(this);
            }
        }
        static void CheckCard() {
            using(var d=new FolderBrowserDialog { Description="Выбери корень microSD, где находится папка atmosphere. Проверка только для чтения.",ShowNewFolderButton=false }) {
                if(d.ShowDialog()!=DialogResult.OK) return;
                try { MessageBox.Show(CardReport(d.SelectedPath),"Проверка microSD"); }
                catch(Exception ex) { MessageBox.Show(ex.Message,"Проверка microSD"); }
            }
        }
        internal static string CardReport(string root) {
            string atmosphere=Path.Combine(root,"atmosphere");
            if(!Directory.Exists(atmosphere)) return "Папка atmosphere не найдена. Выбери корень microSD.";
            string module=Path.Combine(atmosphere,@"contents\430000000000000B");
            if(!Directory.Exists(module)) return "Папка модуля 430000000000000B не найдена. Проверь совместимость и релиз usb-botbase.";
            string file=Path.Combine(module,"config.cfg");
            string mode="config.cfg отсутствует. По умолчанию версия Koi-3088 использует USB.";
            if(File.Exists(file)) {
                if(new FileInfo(file).Length>128) mode="Проверь config.cfg вручную. Необычный размер файла.";
                else {
                    string s=File.ReadAllText(file).Trim().ToLowerInvariant();
                    mode=s=="usb" ? "В config.cfg указан режим USB." : s=="wifi" ?
                        "В config.cfg указан Wi-Fi. Для кабеля нужен usb." : "Неизвестный режим в config.cfg.";
                }
            }
            string binary=Path.Combine(module,"exefs.nsp");
            string identity="Файл модуля exefs.nsp отсутствует.";
            if(File.Exists(binary)) {
                identity="Другая сборка. Содержимое не совпадает с usb-botbase 2.5.";
                if(new FileInfo(binary).Length==187914) {
                    using(var digest=System.Security.Cryptography.SHA256.Create())
                    using(var stream=File.OpenRead(binary))
                        if(BitConverter.ToString(digest.ComputeHash(stream)).Replace("-","")==
                            "F2FA7D289DD450CEB07417CDD3F7B906067FB225718084E6C6989DA3C396E695")
                            identity="Файл модуля совпадает с релизом usb-botbase 2.5.";
                }
            }
            return identity+"\n"+mode+
                (File.Exists(Path.Combine(module,@"flags\boot2.flag")) ? "\nНайден флаг автозапуска." : "\nФлаг автозапуска boot2.flag не найден.")+
                "\n\nПосле загрузки 4IFIR проверь USB в главном окне.";
        }
        static void Open(string url) {
            try { Process.Start(new ProcessStartInfo(url){UseShellExecute=true}); }
            catch(Exception e) { MessageBox.Show(e.Message); }
        }
        [STAThread] static void Main() {
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Window());
        }
    }
}
