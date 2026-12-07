using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace BerikPOS
{
    // Программа папкалары
    static class Paths
    {
        public static readonly string App = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        public static readonly string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "BerikPOS");
        public static string Php => Path.Combine(App, "php");
        public static string MariaDb => Path.Combine(App, "mariadb");
        public static string Www => Path.Combine(App, "www");          // www\site = pos.berik.c, www\local = синхрон агенті
        public static string DbData => Path.Combine(Data, "db");
        public static string Logs => Path.Combine(Data, "logs");
        public static string WebView => Path.Combine(Data, "webview");
        public static string Runtime => Path.Combine(Data, "runtime.json");
        public static string Settings => Path.Combine(Data, "settings.json");
    }

    static class Json
    {
        static readonly JavaScriptSerializer S = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        public static Dictionary<string, object> Parse(string s)
        {
            try { return S.Deserialize<Dictionary<string, object>>(s) ?? new Dictionary<string, object>(); }
            catch { return new Dictionary<string, object>(); }
        }
        public static string Write(object o) => S.Serialize(o);
        public static string Str(this Dictionary<string, object> d, string k) => d != null && d.TryGetValue(k, out var v) && v != null ? Convert.ToString(v) : null;
        public static bool Bool(this Dictionary<string, object> d, string k) => d != null && d.TryGetValue(k, out var v) && v is bool b && b;
        public static int Int(this Dictionary<string, object> d, string k) { int.TryParse(d.Str(k), out var i); return i; }
    }

    static class Log
    {
        static readonly object L = new object();
        public static void W(string msg)
        {
            try
            {
                lock (L)
                {
                    Directory.CreateDirectory(Paths.Logs);
                    File.AppendAllText(Path.Combine(Paths.Logs, "app-" + DateTime.Now.ToString("yyyy-MM") + ".log"),
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + msg + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch { }
        }
    }

    // MariaDB + PHP процестерін іске қосу/тоқтату
    class Engine : IDisposable
    {
        public int DbPort, SitePort, AgentPort;
        string dbPass;
        readonly List<Process> procs = new List<Process>();
        public const string DbName = "berik_local";

        static int FreePort(int start)
        {
            for (int p = start; p < start + 200; p++)
            {
                try { var l = new TcpListener(IPAddress.Loopback, p); l.Start(); l.Stop(); return p; } catch { }
            }
            throw new Exception("Бос порт табылмады");
        }

        static bool PortOpen(int port)
        {
            try { using (var c = new TcpClient()) { var r = c.BeginConnect(IPAddress.Loopback, port, null, null); bool ok = r.AsyncWaitHandle.WaitOne(300); if (ok) c.EndConnect(r); return ok && c.Connected; } }
            catch { return false; }
        }

        public void Start(Action<string> status)
        {
            Directory.CreateDirectory(Paths.Data);
            Directory.CreateDirectory(Paths.Logs);
            var rt = File.Exists(Paths.Runtime) ? Json.Parse(File.ReadAllText(Paths.Runtime)) : new Dictionary<string, object>();
            dbPass = rt.Str("db_pass");
            if (string.IsNullOrEmpty(dbPass)) { dbPass = Guid.NewGuid().ToString("N").Substring(0, 20); }

            // 1) База
            string mysqld = Path.Combine(Paths.MariaDb, "bin", File.Exists(Path.Combine(Paths.MariaDb, "bin", "mariadbd.exe")) ? "mariadbd.exe" : "mysqld.exe");
            if (!Directory.Exists(Path.Combine(Paths.DbData, "mysql")))
            {
                status("Базаны бірінші рет дайындау...");
                string inst = Path.Combine(Paths.MariaDb, "bin", File.Exists(Path.Combine(Paths.MariaDb, "bin", "mariadb-install-db.exe")) ? "mariadb-install-db.exe" : "mysql_install_db.exe");
                Directory.CreateDirectory(Paths.DbData);
                var ip = Run(inst, $"--datadir=\"{Paths.DbData}\" --password={dbPass}", true);
                ip.WaitForExit(180000);
                if (!Directory.Exists(Path.Combine(Paths.DbData, "mysql"))) throw new Exception("Базаны дайындау сәтсіз аяқталды (logs папкасын қараңыз)");
                rt["db_pass"] = dbPass;
                File.WriteAllText(Paths.Runtime, Json.Write(rt));
            }
            DbPort = FreePort(3317);
            status("База іске қосылуда...");
            procs.Add(Run(mysqld, $"--defaults-file=\"{WriteMyIni()}\" --console", false));
            for (int i = 0; i < 120 && !PortOpen(DbPort); i++) Thread.Sleep(250);
            if (!PortOpen(DbPort)) throw new Exception("База іске қосылмады");

            // 2) PHP: касса сайты және синхрон агенті (бөлек, бір-бірін күттірмеу үшін)
            WriteDbConfig();
            string ini = WritePhpIni();
            string php = Path.Combine(Paths.Php, "php.exe");
            StartPhp(php, ini);
            if (!PhpUp())
            {
                // PHP іске қосылмады (2026-12-07: клиент компьютерінде «agent (Unable to connect to the remote server)»).
                // Жиі себебі: компьютерде ескі Visual C++ 2015 runtime тұр, ал PHP 8.2-ге жаңасы (14.29+) керек.
                string diag = PhpDiag(php, ini, out int code);
                Log.W($"php not started: exit={code} {diag}");
                string vc = Path.Combine(Paths.App, "redist", "vc_redist.x86.exe");
                if (File.Exists(vc))
                {
                    status("Visual C++ runtime орнатылуда (рұқсат сұраса «Иә» басыңыз)...");
                    try
                    {
                        var vp = Process.Start(new ProcessStartInfo(vc, "/install /passive /norestart") { UseShellExecute = true, Verb = "runas" });
                        vp.WaitForExit(600000);
                        Log.W("vc_redist exit: " + vp.ExitCode);
                    }
                    catch (Exception ex) { Log.W("vc_redist: " + ex.Message); }
                    StopPhp();
                    status("Касса іске қосылуда...");
                    StartPhp(php, ini);
                }
                if (!PhpUp())
                {
                    diag = PhpDiag(php, ini, out code);
                    Log.W($"php still not started: exit={code} {diag}");
                    throw new Exception("Касса сервері (PHP) іске қосылмады." +
                        (string.IsNullOrWhiteSpace(diag) ? "" : "\n" + diag.Trim()) +
                        "\n\nКөмектеседі: Microsoft Visual C++ 2015-2022 (x86) орнатып, компьютерді қайта қосыңыз; антивирус php.exe-ні бұғаттамағанын тексеріңіз.");
                }
            }
            Log.W($"started db:{DbPort} site:{SitePort} agent:{AgentPort}");
        }

        readonly List<Process> phpProcs = new List<Process>();

        void StartPhp(string php, string ini)
        {
            phpExe = php; phpIni = ini;
            SitePort = FreePort(8317);
            var a = Run(php, $"-c \"{ini}\" -S 127.0.0.1:{SitePort} -t \"{Path.Combine(Paths.Www, "site")}\"", false);
            AgentPort = FreePort(SitePort + 1);
            var b = Run(php, $"-c \"{ini}\" -S 127.0.0.1:{AgentPort} -t \"{Paths.Www}\"", false);
            procs.Add(a); procs.Add(b); phpProcs.Add(a); phpProcs.Add(b);
            // Баяу/ескі компьютерде PHP кешірек ашылады: 30 сек күтеміз, процесс құласа бірден тоқтаймыз
            for (int i = 0; i < 150 && !PhpUp(); i++)
            {
                if (a.HasExited || b.HasExited) { Thread.Sleep(300); break; }
                Thread.Sleep(200);
            }
        }

        bool PhpUp() => PortOpen(SitePort) && PortOpen(AgentPort);

        string phpExe, phpIni;
        readonly object phpLock = new object();

        // Жұмыс кезінде PHP құласа (антивирус, ұйқы режимі), сол порттарда қайта іске қосу
        public bool EnsurePhp()
        {
            lock (phpLock)
            {
                if (phpExe == null) return false;
                if (PhpUp()) return true;
                Log.W("php down, restarting");
                foreach (var p in phpProcs) { try { if (!p.HasExited) p.Kill(); } catch { } procs.Remove(p); }
                phpProcs.Clear();
                if (!PortOpen(SitePort)) { var a = Run(phpExe, $"-c \"{phpIni}\" -S 127.0.0.1:{SitePort} -t \"{Path.Combine(Paths.Www, "site")}\"", false); procs.Add(a); phpProcs.Add(a); }
                if (!PortOpen(AgentPort)) { var b = Run(phpExe, $"-c \"{phpIni}\" -S 127.0.0.1:{AgentPort} -t \"{Paths.Www}\"", false); procs.Add(b); phpProcs.Add(b); }
                for (int i = 0; i < 75 && !PhpUp(); i++) Thread.Sleep(200);
                return PhpUp();
            }
        }

        void StopPhp()
        {
            foreach (var p in phpProcs) { try { if (!p.HasExited) p.Kill(); } catch { } procs.Remove(p); }
            phpProcs.Clear();
        }

        // php -v іске қосып, неге ашылмайтынын жазып алу (DLL жоқ, VC runtime ескі, т.б.)
        static string PhpDiag(string php, string ini, out int code)
        {
            code = 0;
            try
            {
                if (!File.Exists(php)) return "php.exe табылмады: " + php;
                var psi = new ProcessStartInfo(php, $"-c \"{ini}\" -v")
                {
                    UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(php),
                    RedirectStandardOutput = true, RedirectStandardError = true
                };
                using (var p = Process.Start(psi))
                {
                    var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(20000)) { try { p.Kill(); } catch { } return "php.exe жауап бермеді (антивирус?)"; }
                    code = p.ExitCode;
                    string txt = (e.Result + " " + o.Result).Trim();
                    if (code == -1073741515 || code == -1073741701 || code == -1073741511) txt = "Visual C++ runtime жоқ немесе ескі (код " + code + "). " + txt;
                    if (code == 0 && txt.StartsWith("PHP ")) txt = "php.exe іске қосылады, бірақ сервер порты ашылмады (антивирус/брандмауэр?). " + txt.Split('\n')[0];
                    return txt.Length > 600 ? txt.Substring(0, 600) : txt;
                }
            }
            catch (Exception ex) { return "php.exe: " + ex.Message; }
        }

        string WriteMyIni()
        {
            string p = Path.Combine(Paths.Data, "my.ini");
            File.WriteAllText(p, string.Join("\r\n", new[] {
                "[mysqld]",
                "datadir=" + Paths.DbData.Replace('\\', '/'),
                "port=" + DbPort,
                "bind-address=127.0.0.1",
                "character-set-server=utf8mb4",
                "collation-server=utf8mb4_unicode_ci",
                "sql_mode=NO_ENGINE_SUBSTITUTION",
                "innodb_buffer_pool_size=128M",
                "innodb_flush_log_at_trx_commit=1",
                "max_allowed_packet=64M",
                "log-error=" + Path.Combine(Paths.Logs, "mariadb.err").Replace('\\', '/'),
                ""
            }));
            return p;
        }

        void WriteDbConfig()
        {
            // pos.berik.c config/db.php — жергілікті базаға
            string p = Path.Combine(Paths.Www, "site", "config", "db.php");
            string php = "<?php\r\n// Офлайн программа өзі жазады, қолмен өзгертпеңіз\r\nclass db {\r\n" +
                "  public static $host = '127.0.0.1';\r\n  public static $port = " + DbPort + ";\r\n" +
                "  public static $user = 'root';\r\n  public static $pass = '" + dbPass + "';\r\n" +
                "  public static $name = '" + DbName + "';\r\n  public static $connect = null;\r\n" +
                "  public function __construct() {\r\n" +
                "    if (self::$connect) return;\r\n" +
                "    self::$connect = mysqli_connect(self::$host, self::$user, self::$pass, '', self::$port);\r\n" +
                "    if (!self::$connect) exit('Жергілікті база қосылмады');\r\n" +
                "    mysqli_query(self::$connect, 'CREATE DATABASE IF NOT EXISTS `" + DbName + "` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci');\r\n" +
                "    mysqli_select_db(self::$connect, self::$name);\r\n    mysqli_set_charset(self::$connect, 'utf8mb4');\r\n" +
                "    mysqli_report(MYSQLI_REPORT_OFF);\r\n  }\r\n" +
                "  public static function query($sql) { return mysqli_query(self::$connect, $sql); }\r\n}\r\n";
            File.WriteAllText(p, php, new UTF8Encoding(false));
        }

        string WritePhpIni()
        {
            string p = Path.Combine(Paths.Data, "php.ini");
            string ext = Path.Combine(Paths.Php, "ext").Replace('\\', '/');
            string sess = Path.Combine(Paths.Data, "sessions");
            Directory.CreateDirectory(sess);
            File.WriteAllText(p, string.Join("\r\n", new[] {
                "[PHP]",
                "extension_dir=\"" + ext + "\"",
                "extension=mysqli", "extension=curl", "extension=mbstring", "extension=openssl", "extension=fileinfo", "extension=gd",
                "short_open_tag=On",
                // Жылдамдық: PHP файлдары әр сұрауда қайта компиляцияланбасын (OPcache), жол іздеу кэші
                "zend_extension=opcache",
                "opcache.enable=1", "opcache.enable_cli=1", "opcache.memory_consumption=96", "opcache.interned_strings_buffer=16",
                "opcache.max_accelerated_files=10000", "opcache.validate_timestamps=1", "opcache.revalidate_freq=2",
                "realpath_cache_size=4096K", "realpath_cache_ttl=600",
                "display_errors=Off",
                "log_errors=On",
                "error_log=\"" + Path.Combine(Paths.Logs, "php.log").Replace('\\', '/') + "\"",
                "error_reporting=E_ALL & ~E_NOTICE & ~E_WARNING & ~E_DEPRECATED",
                "memory_limit=512M",
                "max_execution_time=300",
                "post_max_size=64M", "upload_max_filesize=32M",
                "date.timezone=Asia/Aqtau",
                "session.save_path=\"" + sess.Replace('\\', '/') + "\"",
                "curl.cainfo=\"" + Path.Combine(Paths.Php, "cacert.pem").Replace('\\', '/') + "\"",
                "openssl.cafile=\"" + Path.Combine(Paths.Php, "cacert.pem").Replace('\\', '/') + "\"",
                ""
            }));
            return p;
        }

        Process Run(string exe, string args, bool wait)
        {
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(exe),
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            psi.EnvironmentVariables["BERIK_OFFLINE"] = "1";
            psi.EnvironmentVariables["BERIK_DATA"] = Paths.Data;
            var pr = new Process { StartInfo = psi, EnableRaisingEvents = true };
            string name = Path.GetFileNameWithoutExtension(exe);
            pr.OutputDataReceived += (s, e) => { };
            pr.ErrorDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data) && name != "php") Log.W(name + ": " + e.Data); };
            pr.Start();
            pr.BeginOutputReadLine(); pr.BeginErrorReadLine();
            JobObject.Add(pr); // программа құласа да, процестер бірге жабылады
            return pr;
        }

        public void Dispose()
        {
            // Базаны дұрыс жабу (мәлімет жоғалмасын)
            try
            {
                string adm = Path.Combine(Paths.MariaDb, "bin", File.Exists(Path.Combine(Paths.MariaDb, "bin", "mariadb-admin.exe")) ? "mariadb-admin.exe" : "mysqladmin.exe");
                if (DbPort > 0 && File.Exists(adm)) Run(adm, $"-h127.0.0.1 -P{DbPort} -uroot -p{dbPass} shutdown", true).WaitForExit(20000);
            }
            catch (Exception ex) { Log.W("db shutdown: " + ex.Message); }
            foreach (var p in procs) { try { if (!p.HasExited) { if (Path.GetFileName(p.StartInfo.FileName).StartsWith("php")) p.Kill(); else if (!p.WaitForExit(15000)) p.Kill(); } } catch { } }
        }
    }

    // Синхрон агентіне (www\local\sync.php) сұраныс
    class Agent
    {
        readonly int port;
        readonly Engine engine;
        public Agent(int port, Engine engine = null) { this.port = port; this.engine = engine; }
        public Dictionary<string, object> Call(string action, object body = null, int timeoutMs = 330000)
        {
            var r = Call1(action, body, timeoutMs);
            // Ішкі сервер (PHP) құлаған болса, қайта іске қосып, бір рет қайталаймыз
            if (r.Str("error") == "agent" && engine != null && r.Str("retry") == "1")
            {
                Log.W("agent " + action + ": " + r.Str("detail"));
                if (engine.EnsurePhp()) r = Call1(action, body, timeoutMs);
            }
            return r;
        }

        Dictionary<string, object> Call1(string action, object body, int timeoutMs)
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create($"http://127.0.0.1:{port}/local/sync.php?a={action}");
                req.Timeout = timeoutMs; req.ReadWriteTimeout = timeoutMs; req.Proxy = null;
                if (body != null)
                {
                    req.Method = "POST"; req.ContentType = "application/json";
                    var b = Encoding.UTF8.GetBytes(Json.Write(body));
                    using (var s = req.GetRequestStream()) s.Write(b, 0, b.Length);
                }
                HttpWebResponse resp;
                try { resp = (HttpWebResponse)req.GetResponse(); }
                catch (WebException we) when (we.Response != null) { resp = (HttpWebResponse)we.Response; }
                using (resp) using (var r = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) return Json.Parse(r.ReadToEnd());
            }
            catch (Exception ex)
            {
                bool conn = ex is WebException we2 && (we2.Status == WebExceptionStatus.ConnectFailure || we2.Status == WebExceptionStatus.ConnectionClosed || we2.Status == WebExceptionStatus.ReceiveFailure);
                return new Dictionary<string, object> { ["ok"] = false, ["error"] = "agent", ["detail"] = ex.Message, ["retry"] = conn ? "1" : "0" };
            }
        }
    }
}
