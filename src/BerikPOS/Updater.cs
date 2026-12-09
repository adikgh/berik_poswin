using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using System.Windows.Forms;

namespace BerikPOS
{
    // Жаңа нұсқаны GitHub Releases-тен тексеру: adikgh/berik_poswin, файл BerikPOS-Setup-x.y.z.exe
    // v1.0.40: жүктелу жолағы (МБ, %), үзілсе жалғастыру, бір уақытта екі жаңарту жоқ,
    // орнату әкімші рұқсатынсыз (/CURRENTUSER), болмаса ғана UAC сұралады, түсінікті қате мәтіні.
    static class Updater
    {
        const string Api = "https://api.github.com/repos/adikgh/berik_poswin/releases/latest";

        public static Agent Agent;
        static int busy; // 1 = жаңарту жүріп жатыр (автотексеру мен батырма бір уақытта қосылмасын)

        static string Dir => Path.Combine(Paths.Data, "upd");

        public static void CheckLater(Form owner, Func<Task> pushFirst)
        {
            var t = new System.Windows.Forms.Timer { Interval = 30000 };
            t.Tick += async (s, e) => { t.Stop(); await Check(owner, pushFirst); };
            t.Start();
        }

        public static async Task Check(Form owner, Func<Task> pushFirst, bool manual = false)
        {
            if (Interlocked.Exchange(ref busy, 1) == 1)
            {
                if (manual) Ui.Msg(owner, "Жаңарту жүріп жатыр, біраз күтіңіз.", "Жаңарту");
                return;
            }
            try { await Run(owner, pushFirst, manual); }
            finally { Interlocked.Exchange(ref busy, 0); }
        }

        static async Task Run(Form owner, Func<Task> pushFirst, bool manual)
        {
            string tag = null, url = null; long size = 0; bool viaPhp = false;
            try
            {
                try
                {
                    var rel = await Task.Run(() =>
                    {
                        var wc = new WebClient(); wc.Headers["User-Agent"] = "BerikPOS"; wc.Encoding = System.Text.Encoding.UTF8;
                        return new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(wc.DownloadString(Api));
                    });
                    tag = rel.Str("tag_name");
                    if (rel["assets"] is System.Collections.ArrayList assets)
                        foreach (var a in assets)
                            if (a is Dictionary<string, object> d && (d.Str("name") ?? "").EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                            { url = d.Str("browser_download_url"); long.TryParse(Convert.ToString(d.ContainsKey("size") ? d["size"] : null), out size); }
                }
                catch (Exception ex)
                {
                    // Windows 7: .NET GitHub-қа қосыла алмайды (TLS шифрлары) — программаның ішкі PHP-сі (curl/OpenSSL) арқылы
                    Log.W("update .net: " + ex.Message);
                    if (Agent == null) throw;
                    var r = await Task.Run(() => Agent.Call("upd_release", null, 90000));
                    if (!r.Bool("ok")) throw new Exception(r.Str("detail") ?? r.Str("error") ?? "байланыс жоқ");
                    tag = r.Str("tag"); url = r.Str("url"); size = r.Int("size"); viaPhp = true;
                }
            }
            catch (Exception ex)
            {
                Log.W("update: " + ex.Message);
                if (manual) Ui.Msg(owner, "Жаңа нұсқаны тексеру мүмкін болмады.\n" + Why(ex), "Жаңарту", error: true);
                return;
            }

            tag = (tag ?? "").TrimStart('v');
            if (!Version.TryParse(tag, out var nv) || nv <= Version.Parse(Program.Version))
            { if (manual) Ui.Msg(owner, "Программа жаңа: нұсқасы " + Program.Version + ". Жаңарту керек емес.", "Жаңарту"); return; }
            if (url == null) { if (manual) Ui.Msg(owner, "Жаңа нұсқа әлі дайын емес, біраздан кейін қайталаңыз.", "Жаңарту"); return; }
            if (Ui.Msg(owner, $"Жаңа нұсқа бар: {tag}\nҚазір жаңартамыз ба? Программа 1–2 минутқа жабылып, өзі қайта ашылады. Заказдар өшпейді.",
                "Жаңарту", yesNo: true) != DialogResult.Yes) return;

            string file;
            using (var pf = new ProgressForm(tag, size))
            {
                pf.Show(owner);
                owner.Enabled = false;
                try { file = await Download(tag, url, size, viaPhp, pf); }
                catch (OperationCanceledException) { return; }
                catch (Exception ex)
                {
                    Log.W("update dl: " + ex);
                    owner.Enabled = true; pf.Hide();
                    Ui.Msg(owner, "Жаңа нұсқа жүктелмеді.\n" + Why(ex) + "\n\nКейін мәзірден «Программаны жаңарту» арқылы қайталаңыз: жүктелген бөлігі сақталады.", "Жаңарту", error: true);
                    return;
                }
                finally { owner.Enabled = true; }
                pf.Status("Жүктелді. Заказдар серверге жіберілуде...", true);
                try { await pushFirst(); } catch (Exception ex) { Log.W("update push: " + ex.Message); }
                pf.Status("Орнатылуда: программа жабылып, өзі қайта ашылады...", true);
                await Task.Delay(600);
            }
            if (!Launch(file, tag))
            {
                Ui.Msg(owner, "Орнатқыш ашылмады. Файл: " + file + "\nОны өзіңіз ашып орнатыңыз.", "Жаңарту", error: true);
                return;
            }
            owner.Close();
        }

        // Қатенің түсінікті себебі
        static string Why(Exception ex)
        {
            var e = ex; while (e.InnerException != null && !(e is WebException) && !(e is IOException) && !(e is UnauthorizedAccessException)) e = e.InnerException;
            if (e is WebException we)
            {
                switch (we.Status)
                {
                    case WebExceptionStatus.NameResolutionFailure: return "Интернет жоқ (github.com табылмады). Интернетті тексеріңіз.";
                    case WebExceptionStatus.Timeout: return "Интернет өте баяу, байланыс үзілді.";
                    case WebExceptionStatus.ConnectFailure: return "github.com-ға қосылу мүмкін болмады (интернет, антивирус не файрвол бөгеп тұр).";
                    case WebExceptionStatus.SecureChannelFailure:
                    case WebExceptionStatus.TrustFailure: return "Қауіпсіз байланыс орнамады (Windows ескі не компьютер уақыты қате).";
                }
                return "Интернет қатесі: " + we.Message;
            }
            if (e is UnauthorizedAccessException) return "Папкаға жазуға рұқсат жоқ: " + Dir;
            if (e is IOException io) return "Дискіге жазу қатесі (орын жетпеуі мүмкін): " + io.Message;
            return "(" + ex.Message + ")";
        }

        // Жүктеу: ProgramData\BerikPOS\upd ішіне, .part файлына, үзілсе сол жерден жалғасады (3 рет қайталау)
        static async Task<string> Download(string tag, string url, long size, bool viaPhp, ProgressForm pf)
        {
            Directory.CreateDirectory(Dir);
            string name = "BerikPOS-Setup-" + tag + ".exe", file = Path.Combine(Dir, name), part = file + ".part";
            foreach (var f in Directory.GetFiles(Dir)) // ескі нұсқалардың орнатқыштары
                if (!Path.GetFileName(f).StartsWith(name, StringComparison.OrdinalIgnoreCase)) try { File.Delete(f); } catch { }
            if (File.Exists(file) && (size > 0 ? new FileInfo(file).Length == size : new FileInfo(file).Length > 1000000)) return file;
            try { if (File.Exists(file)) File.Delete(file); } catch { }

            Exception last = null;
            if (!viaPhp)
                for (int i = 0; i < 3; i++)
                {
                    try { await Task.Run(() => Fetch(url, part, size, pf)); last = null; break; }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { last = ex; Log.W("update dl .net " + (i + 1) + ": " + ex.Message); if (pf.Cancelled) throw new OperationCanceledException(); pf.Status("Байланыс үзілді, қайта жалғануда..."); await Task.Delay(3000); }
                }
            if (viaPhp || last != null)
            {
                if (Agent == null) throw last ?? new Exception("жүктелмеді");
                // Ішкі PHP (curl) арқылы: файл өсуін бақылап, жолақты жылжытамыз
                string tmp = Path.Combine(Dir, "dl-" + name);
                try { File.Delete(tmp); } catch { }
                var t = new System.Windows.Forms.Timer { Interval = 500 };
                t.Tick += (s, e) => { try { if (File.Exists(tmp)) pf.Set(new FileInfo(tmp).Length, size); } catch { } };
                t.Start();
                try
                {
                    var call = Task.Run(() => Agent.Call("upd_download", new Dictionary<string, object> { ["url"] = url, ["file"] = tmp }, 1800000));
                    while (!call.IsCompleted) { if (pf.Cancelled) throw new OperationCanceledException(); await Task.Delay(300); }
                    var r = await call;
                    if (!r.Bool("ok")) throw last ?? new Exception(r.Str("detail") ?? r.Str("error") ?? "жүктелмеді");
                }
                finally { t.Stop(); t.Dispose(); }
                try { File.Delete(part); } catch { }
                part = tmp;
            }
            long got = new FileInfo(part).Length;
            if (size > 0 ? got != size : got < 1000000) throw new IOException("файл толық жүктелмеді (" + got + " байт)");
            File.Move(part, file);
            return file;
        }

        static void Fetch(string url, string part, long size, ProgressForm pf)
        {
            long have = File.Exists(part) ? new FileInfo(part).Length : 0;
            if (size > 0 && have > size) { File.Delete(part); have = 0; }
            if (size > 0 && have == size) return;
            var rq = (HttpWebRequest)WebRequest.Create(url);
            rq.UserAgent = "BerikPOS"; rq.Timeout = 30000; rq.ReadWriteTimeout = 60000; rq.AllowAutoRedirect = true;
            if (have > 0) rq.AddRange(have);
            using (var rs = (HttpWebResponse)rq.GetResponse())
            {
                if (have > 0 && rs.StatusCode != HttpStatusCode.PartialContent) have = 0; // сервер жалғастыруды қолдамаса — басынан
                long total = size > 0 ? size : (rs.ContentLength > 0 ? rs.ContentLength + have : 0);
                using (var src = rs.GetResponseStream())
                using (var dst = new FileStream(part, have > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read))
                {
                    var buf = new byte[81920]; int n; long done = have; var sw = Stopwatch.StartNew();
                    pf.Set(done, total);
                    while ((n = src.Read(buf, 0, buf.Length)) > 0)
                    {
                        if (pf.Cancelled) throw new OperationCanceledException();
                        dst.Write(buf, 0, n); done += n;
                        if (sw.ElapsedMilliseconds > 200) { pf.Set(done, total); sw.Restart(); }
                    }
                    pf.Set(done, total);
                }
            }
        }

        // Орнатқышты іске қосу. Алдымен әкімші рұқсатынсыз (/CURRENTUSER: C:\BerikPOS папкасына Users жаза алады),
        // сәтсіз болса ғана әкімші рұқсатымен (UAC). Соңында программа ашылмаған болса, өзіміз ашамыз.
        static bool Launch(string file, string tag)
        {
            string log = Path.Combine(Paths.Logs, "setup-" + tag + ".log");
            string exe = Path.Combine(Paths.App, "BerikPOS.exe");
            try
            {
                Directory.CreateDirectory(Paths.Logs);
                string ps = Path.Combine(Dir, "run-update.ps1");
                File.WriteAllText(ps,
                    "$f = '" + Q(file) + "'; $log = '" + Q(log) + "'; $app = '" + Q(exe) + "'\r\n" +
                    "$p = Start-Process -FilePath $f -ArgumentList @('/CURRENTUSER','/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART',('/LOG=' + $log)) -PassThru\r\n" +
                    "$p.WaitForExit()\r\n" +
                    "if ($p.ExitCode -ne 0) {\r\n" +
                    "  try { $p = Start-Process -FilePath $f -ArgumentList @('/SILENT','/SUPPRESSMSGBOXES','/NORESTART',('/LOG=' + $log + '.admin.log')) -Verb RunAs -PassThru; $p.WaitForExit() } catch {}\r\n" +
                    "}\r\n" +
                    "Start-Sleep -Seconds 4\r\n" +
                    "if (-not (Get-Process -Name BerikPOS -ErrorAction SilentlyContinue)) { Start-Process -FilePath $app }\r\n",
                    new System.Text.UTF8Encoding(true));
                Process.Start(new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + ps + "\"")
                { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Dir });
                return true;
            }
            catch (Exception ex)
            {
                Log.W("update launch ps: " + ex.Message);
                try { Process.Start(file, "/SILENT /SUPPRESSMSGBOXES /NORESTART /LOG=\"" + log + "\""); return true; }
                catch (Exception ex2) { Log.W("update launch: " + ex2.Message); return false; }
            }
        }
        static string Q(string s) => s.Replace("'", "''");
    }

    // Жүктелу терезесі: жасыл жолақ, «45 / 180 МБ · 25%», «Бас тарту»
    class ProgressForm : UiForm
    {
        readonly Label info, pct;
        readonly Bar bar;
        readonly UiButton cancel;
        public volatile bool Cancelled;

        public ProgressForm(string tag, long size) : base("Жаңарту", 460)
        {
            var t = Ui.Para("Жаңа нұсқа " + tag + " жүктелуде" + (size > 0 ? " (" + Mb(size) + " МБ)" : "") + ". Жүктеліп болған соң программа өзі жабылып, жаңарып қайта ашылады.", Ui.F(11f), Ui.Text, Inner);
            AddBody(t, 14);
            bar = new Bar { Height = 14 };
            AddBody(bar, 10);
            pct = new Label { Font = Ui.Semi(12f), ForeColor = Ui.Text, AutoSize = false, Height = 26, Text = "0%", BackColor = Ui.Bg };
            AddBody(pct, 2);
            info = new Label { Font = Ui.F(10f), ForeColor = Ui.Muted, AutoSize = false, Height = 22, Text = "Байланыс орнатылуда...", BackColor = Ui.Bg };
            AddBody(info, 6);
            cancel = new UiButton("Бас тарту", UiButton.Kind.Light);
            cancel.Click += (s, e) => { Cancelled = true; cancel.Enabled = false; info.Text = "Тоқтатылуда..."; };
            AddFoot(cancel);
            Finish();
            StartPosition = FormStartPosition.CenterParent;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (Owner != null) Location = new Point(Owner.Left + (Owner.Width - Width) / 2, Owner.Top + (Owner.Height - Height) / 2);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // × басылса — терезе жабылмайды, «Бас тарту» сияқты тоқтатады (терезені код өзі жабады)
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; if (cancel.Enabled) cancel.PerformClick(); }
            base.OnFormClosing(e);
        }

        static string Mb(long b) => (b / 1048576.0).ToString(b >= 100L * 1048576 ? "0" : "0.0");

        long lastB; DateTime lastT = DateTime.Now; double speed;
        public void Set(long done, long total)
        {
            if (IsDisposed) return;
            if (InvokeRequired) { try { BeginInvoke((Action)(() => Set(done, total))); } catch { } return; }
            var now = DateTime.Now; double dt = (now - lastT).TotalSeconds;
            if (dt >= 1) { double s = (done - lastB) / dt; speed = speed <= 0 ? s : speed * .7 + s * .3; lastB = done; lastT = now; }
            if (total > 0)
            {
                int p = (int)Math.Min(100, done * 100 / total);
                bar.Value = p / 100.0; pct.Text = p + "%";
                string left = speed > 1000 && done < total ? " · ~" + Left((total - done) / speed) : "";
                info.Text = Mb(done) + " / " + Mb(total) + " МБ" + (speed > 1000 ? " · " + Mb((long)speed) + " МБ/с" : "") + left;
            }
            else { bar.Value = -1; pct.Text = Mb(done) + " МБ"; info.Text = "Жүктелуде..."; }
        }
        static string Left(double sec) => sec >= 60 ? (int)Math.Ceiling(sec / 60) + " мин қалды" : (int)Math.Max(1, sec) + " сек қалды";

        public void Status(string text, bool done = false)
        {
            if (IsDisposed) return;
            if (InvokeRequired) { try { BeginInvoke((Action)(() => Status(text, done))); } catch { } return; }
            info.Text = text;
            if (done) { bar.Value = 1; pct.Text = "100%"; cancel.Enabled = false; }
        }

        // Жасыл жолақ (WinForms ProgressBar Windows стилінде, касса дизайнына келмейді)
        class Bar : Control
        {
            double v; int phase;
            readonly System.Windows.Forms.Timer anim = new System.Windows.Forms.Timer { Interval = 40 };
            public Bar()
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
                anim.Tick += (s, e) => { phase = (phase + 6) % 1000; Invalidate(); };
            }
            // 0..1, -1 = белгісіз (жылжитын жолақ)
            public double Value { get => v; set { v = value; if (v < 0) anim.Start(); else anim.Stop(); Invalidate(); } }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics; g.Clear(Parent?.BackColor ?? Ui.Bg);
                var r = ClientRectangle; float rad = r.Height / 2f;
                Ui.Box(g, r, rad, Ui.Line);
                if (v < 0)
                {
                    int w = r.Width / 4, x = (int)((r.Width + w) * (phase / 1000.0)) - w;
                    g.SetClip(r); Ui.Box(g, new Rectangle(x, 0, w, r.Height), rad, Ui.Green); g.ResetClip();
                }
                else if (v > 0) Ui.Box(g, new Rectangle(0, 0, Math.Max(r.Height, (int)(r.Width * Math.Min(1, v))), r.Height), rad, Ui.Green);
            }
            protected override void Dispose(bool disposing) { if (disposing) anim.Dispose(); base.Dispose(disposing); }
        }
    }
}
