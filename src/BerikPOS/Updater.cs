using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using System.Windows.Forms;

namespace BerikPOS
{
    // Жаңа нұсқаны GitHub Releases-тен тексеру: adikgh/berik_poswin, файл BerikPOS-Setup-x.y.z.exe
    static class Updater
    {
        const string Api = "https://api.github.com/repos/adikgh/berik_poswin/releases/latest";

        public static Agent Agent;

        public static void CheckLater(Form owner, Func<Task> pushFirst)
        {
            var t = new Timer { Interval = 30000 };
            t.Tick += async (s, e) => { t.Stop(); await Check(owner, pushFirst); };
            t.Start();
        }

        public static async Task Check(Form owner, Func<Task> pushFirst, bool manual = false)
        {
            try
            {
                string tag, url = null; bool viaPhp = false;
                try
                {
                    var rel = await Task.Run(() =>
                    {
                        var wc = new WebClient(); wc.Headers["User-Agent"] = "BerikPOS"; wc.Encoding = System.Text.Encoding.UTF8;
                        return new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(wc.DownloadString(Api));
                    });
                    tag = rel.Str("tag_name");
                    if (rel["assets"] is System.Collections.ArrayList assets)
                        foreach (var a in assets) if (a is Dictionary<string, object> d && (d.Str("name") ?? "").EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) url = d.Str("browser_download_url");
                }
                catch (Exception ex)
                {
                    // Windows 7: .NET GitHub-қа қосыла алмайды (TLS шифрлары) — программаның ішкі PHP-сі (curl/OpenSSL) арқылы
                    Log.W("update .net: " + ex.Message);
                    if (Agent == null) throw;
                    var r = await Task.Run(() => Agent.Call("upd_release", null, 90000));
                    if (!r.Bool("ok")) throw new Exception(r.Str("detail") ?? r.Str("error") ?? "байланыс жоқ");
                    tag = r.Str("tag"); url = r.Str("url"); viaPhp = true;
                }
                tag = (tag ?? "").TrimStart('v');
                if (!Version.TryParse(tag, out var nv) || nv <= Version.Parse(Program.Version))
                { if (manual) Ui.Msg(owner, "Программа жаңа: нұсқасы " + Program.Version + ". Жаңарту керек емес.", "Жаңарту"); return; }
                if (url == null) { if (manual) Ui.Msg(owner, "Жаңа нұсқа әлі дайын емес, біраздан кейін қайталаңыз.", "Жаңарту"); return; }
                if (Ui.Msg(owner, $"Жаңа нұсқа бар: {tag}\nҚазір жаңартамыз ба? Программа 1–2 минутқа жабылып, өзі қайта ашылады. Заказдар өшпейді.",
                    "Жаңарту", yesNo: true) != DialogResult.Yes) return;
                if (manual) Ui.Msg(owner, "Жаңа нұсқа жүктелуде (180 МБ, бірнеше минут). «Жақсы» басып, күтіңіз: программа өзі жабылып, жаңарып қайта ашылады.", "Жаңарту");
                string file = Path.Combine(Path.GetTempPath(), "BerikPOS-Setup-" + tag + ".exe");
                owner.UseWaitCursor = true;
                try
                {
                    bool got = false;
                    if (!viaPhp)
                        try { await Task.Run(() => { var wc = new WebClient(); wc.Headers["User-Agent"] = "BerikPOS"; wc.DownloadFile(url, file); }); got = true; }
                        catch (Exception ex) { Log.W("update dl .net: " + ex.Message); }
                    if (!got)
                    {
                        if (Agent == null) throw new Exception("жүктелмеді");
                        var r = await Task.Run(() => Agent.Call("upd_download", new Dictionary<string, object> { ["url"] = url, ["file"] = file }, 1800000));
                        if (!r.Bool("ok")) throw new Exception(r.Str("detail") ?? r.Str("error") ?? "жүктелмеді");
                    }
                }
                finally { owner.UseWaitCursor = false; }
                await pushFirst();
                Process.Start(file, "/SILENT /SUPPRESSMSGBOXES /NORESTART /RESTARTAPP");
                owner.Close();
            }
            catch (Exception ex)
            {
                Log.W("update: " + ex.Message);
                if (manual) Ui.Msg(owner, "Жаңарту сәтсіз: интернетті тексеріңіз.\n(" + ex.Message + ")", "Жаңарту", error: true);
            }
        }
    }
}
