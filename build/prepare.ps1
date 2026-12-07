# Орнатқышқа керек бәрін dist\ папкасына жинайды: PHP, MariaDB, касса сайты (berik_pos), синхрон агенті, программа.
# GitHub Actions (windows) ішінде іске қосылады, қолмен де болады: powershell -File build\prepare.ps1 -Server https://...
param(
  [string]$Server = "",
  [string]$PhpMinor = "8.2",          # 8.3+ Windows 7/8-де жүрмейді
  [string]$MariaVer = "10.4.34",      # Windows 7-мен үйлесімді нұсқа
  [string]$SiteRepo = "https://github.com/adikgh/berik_pos.git",
  [string]$SiteRef = "main"
)
$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$root = Split-Path -Parent $PSScriptRoot
$dist = Join-Path $root "dist"
$tmp = Join-Path $root "tmp"
if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
New-Item -ItemType Directory -Force -Path $dist, $tmp | Out-Null

function Get-File($url, $out) { if (!(Test-Path $out)) { Write-Host "download $url"; Invoke-WebRequest -Uri $url -OutFile $out -UseBasicParsing } }

# --- PHP (NTS x86): 32-бит, Windows 7 32/64-бит бәрінде жүреді ---
$rel = Invoke-RestMethod "https://windows.php.net/downloads/releases/releases.json"
$php = $rel.$PhpMinor
$zipName = ($php.PSObject.Properties | Where-Object { $_.Name -like "nts-vs*-x86" } | Select-Object -First 1).Value.zip.path
$phpZip = Join-Path $tmp $zipName
try { Get-File "https://windows.php.net/downloads/releases/$zipName" $phpZip } catch { Get-File "https://windows.php.net/downloads/releases/archives/$zipName" $phpZip }
Expand-Archive $phpZip (Join-Path $dist "php")
Get-File "https://curl.se/ca/cacert.pem" (Join-Path $dist "php\cacert.pem")
Remove-Item (Join-Path $dist "php\*.pdb"), (Join-Path $dist "php\dev"), (Join-Path $dist "php\extras") -Recurse -Force -ErrorAction SilentlyContinue

# --- MariaDB (32-бит zip) ---
# 32-бит пакеттер кейінгі нұсқаларда жоқ, сондықтан бар болғанын іздейміз
$mz = $null
foreach ($mv in @($MariaVer, "10.4.33", "10.4.32", "10.4.31", "10.4.30", "10.4.28", "10.4.26", "10.4.24", "10.4.22", "10.4.20", "10.4.18", "10.3.39", "10.3.37")) {
  $f = Join-Path $tmp "mariadb-$mv-win32.zip"
  try { Get-File "https://archive.mariadb.org/mariadb-$mv/win32-packages/mariadb-$mv-win32.zip" $f; $mz = $f; $MariaVer = $mv; break } catch { Write-Host "no win32 package: $mv" }
}
if (!$mz) { throw "MariaDB win32 package not found" }
Write-Host "MariaDB $MariaVer (win32)"
Expand-Archive $mz $tmp -Force
Move-Item (Join-Path $tmp "mariadb-$MariaVer-win32") (Join-Path $dist "mariadb")
foreach ($d in "mysql-test", "sql-bench", "include", "lib\*.lib", "data") { Remove-Item (Join-Path $dist "mariadb\$d") -Recurse -Force -ErrorAction SilentlyContinue }
Get-ChildItem (Join-Path $dist "mariadb") -Recurse -Include *.pdb | Remove-Item -Force

# --- Касса сайты ---
$site = Join-Path $dist "www\site"
git clone --depth 1 --branch $SiteRef $SiteRepo $site
Remove-Item (Join-Path $site ".git") -Recurse -Force
Remove-Item (Join-Path $site "config\db.php") -Force -ErrorAction SilentlyContinue
# Офлайнда кэшбэк/сыйлық өшіріледі (клиент балансы офлайнда дұрыс шықпайды)
$loy = Join-Path $site "config\loyalty.php"
if (Test-Path $loy) {
  $c = [IO.File]::ReadAllText($loy)
  $c = $c -replace "public static function on\(\) \{", "public static function on() {`n`t`t`tif (getenv('BERIK_OFFLINE')) return false;"
  [IO.File]::WriteAllText($loy, $c, (New-Object Text.UTF8Encoding $false))
}
# Офлайнда компания бірінші кіргенде таңдалған (базада біреу ғана), сондықтан ?c= сілтемесі керек емес:
# кіру беті компанияны жергілікті базадан өзі алады
$idx = Join-Path $site "index.php"
if (Test-Path $idx) {
  $c = [IO.File]::ReadAllText($idx)
  $c = $c.Replace('if (@$_GET[''c''] || @$_COOKIE[''c''] || @$_SESSION[''c'']) {', 'if (getenv(''BERIK_OFFLINE'')) { $_GET[''c''] = @mysqli_fetch_assoc(db::query("select id from company order by id limit 1"))[''id'']; }' + "`n   " + 'if (@$_GET[''c''] || @$_COOKIE[''c''] || @$_SESSION[''c'']) {')
  [IO.File]::WriteAllText($idx, $c, (New-Object Text.UTF8Encoding $false))
}
# «Кафе / Өзімен» ауыстырғышы: жылжитын фон (tp_seg_sl) тінтуірді ұстап қалмасын
$bcss = Join-Path $site "assets\css\berik.css"
if (Test-Path $bcss) { Add-Content -Path $bcss -Value "`n.tp_seg_sl, .tp_sl{ pointer-events: none; }" -Encoding UTF8 }
# Әдепкі түр (Кафе) CSS-пен бірінші тұрады, фон соның орнына жылжысын (әйтпесе керісінше көрінеді)
$cjs = Join-Path $site "assets\js\cashbox.js"
if (Test-Path $cjs) { [IO.File]::AppendAllText($cjs, [IO.File]::ReadAllText((Join-Path $PSScriptRoot "tpfix.js")), (New-Object Text.UTF8Encoding $false)) }
# Тип сүзгісі мен карточкадағы тип батырмалары: тек компанияда қосулы түрлер (офлайнда жеткізу өшік, локал базада бір компания)
$tq = 'select * from retail_orders_type order by number asc'
$tn = 'select * from retail_orders_type where (id = 1 and (select delivery from company limit 1) = 1) or (id = 2 and (select yourself from company limit 1) = 1) or (id = 4 and (select coffee from company limit 1) = 1) or (id = 3 and (select service from company limit 1) = 1) order by number asc'
foreach ($f in @("orders\index.php", "orders\card.php")) {
  $fp = Join-Path $site $f
  if (Test-Path $fp) { $c = [IO.File]::ReadAllText($fp); if (!$c.Contains($tq)) { Write-Warning "type patch: $f" }; [IO.File]::WriteAllText($fp, $c.Replace($tq, $tn), (New-Object Text.UTF8Encoding $false)) }
}
# Google Fonts (Nunito) интернетсіз де көрінсін: шрифтті ішіне саламыз
try {
  $ua = @{ "User-Agent" = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/109 Safari/537.36" }
  $css = (Invoke-WebRequest "https://fonts.googleapis.com/css2?family=Nunito:wght@200;300;400;600;700;800;900&display=swap" -Headers $ua -UseBasicParsing).Content
  $fdir = Join-Path $site "assets\fonts\nunito"; New-Item -ItemType Directory -Force -Path $fdir | Out-Null
  $i = 0
  foreach ($m in [regex]::Matches($css, "url\((https://[^)]+)\)")) { $i++; $n = "n$i.woff2"; Get-File $m.Groups[1].Value (Join-Path $fdir $n); $css = $css.Replace($m.Groups[1].Value, "/assets/fonts/nunito/$n") }
  [IO.File]::WriteAllText((Join-Path $fdir "nunito.css"), $css)
  $head = Join-Path $site "block\head.php"
  $h = [IO.File]::ReadAllText($head)
  $h = $h -replace 'https://fonts\.googleapis\.com/css2\?family=Nunito[^"]*', '/assets/fonts/nunito/nunito.css'
  [IO.File]::WriteAllText($head, $h, (New-Object Text.UTF8Encoding $false))
} catch { Write-Warning "Nunito: $_" }

# --- Синхрон агенті ---
Copy-Item (Join-Path $root "www\local") (Join-Path $dist "www\local") -Recurse

# --- Программа ---
dotnet publish (Join-Path $root "src\BerikPOS\BerikPOS.csproj") -c Release -o (Join-Path $dist "bin")
Copy-Item (Join-Path $dist "bin\*") $dist -Recurse
Remove-Item (Join-Path $dist "bin") -Recurse -Force
if ($Server) { Set-Content -Path (Join-Path $dist "server.txt") -Value $Server -NoNewline }

# --- WebView2 Windows 7/8 үшін: жаңа WebView2 оларға орнамайды (MicrosoftEdgeUpdate.exe «PackageIdFromFullName» қатесі),
#     сондықтан соңғы қолдайтын 109 Fixed Version runtime программа ішіне dist\webview2 болып салынады (2026-12-07) ---
# Microsoft-тың ескі cab сілтемелері жабылған (404), сондықтан NuGet-тегі WebView2.Runtime.X86 109.0.1518.78 пакеті алынады:
# SHA256 бекітілген және ішіндегі exe/dll-дің Microsoft қолтаңбасы тексеріледі.
$wvPkg = Join-Path $tmp "wv2-109-x86.zip"
Get-File "https://api.nuget.org/v3-flatcontainer/webview2.runtime.x86/109.0.1518.78/webview2.runtime.x86.109.0.1518.78.nupkg" $wvPkg
if ((Get-FileHash $wvPkg -Algorithm SHA256).Hash -ne "6686674DA8F48B4EE6E90DF85FA68A1C717311CD29D88E950FF7F0FDBD12E05B") { throw "WebView2 пакетінің SHA256 сәйкес емес" }
$wvTmp = Join-Path $tmp "wv2"
Expand-Archive $wvPkg $wvTmp -Force
$wvExe = Get-ChildItem $wvTmp -Recurse -Filter "msedgewebview2.exe" | Select-Object -First 1
if (!$wvExe) { throw "WebView2 109 fixed runtime ашылмады" }
foreach ($f in @("msedgewebview2.exe", "msedge.dll", "EmbeddedBrowserWebView.dll")) {
  $fp = Get-ChildItem $wvExe.DirectoryName -Recurse -Filter $f | Select-Object -First 1
  if (!$fp) { continue }
  $sig = Get-AuthenticodeSignature $fp.FullName
  if ($sig.Status -ne "Valid" -or $sig.SignerCertificate.Subject -notmatch "Microsoft") { throw "WebView2 файлы Microsoft қолтаңбасыз: $f ($($sig.Status))" }
}
Move-Item $wvExe.DirectoryName (Join-Path $dist "webview2")
Write-Host "webview2 fixed:" (Get-ChildItem (Join-Path $dist "webview2") -Recurse | Measure-Object -Property Length -Sum).Sum

# --- WebView2 (Windows 10/11-де бар; жоқ болса орнатқыш өзі орнатады) ---
Get-File "https://go.microsoft.com/fwlink/p/?LinkId=2124703" (Join-Path $root "installer\MicrosoftEdgeWebview2Setup.exe")
# Windows 7-де жиі жоқ: PHP-ге VC++ runtime (x86) және программаға .NET Framework 4.8 (web орнатқыш)
Get-File "https://aka.ms/vs/17/release/vc_redist.x86.exe" (Join-Path $root "installer\vc_redist.x86.exe")
Get-File "https://go.microsoft.com/fwlink/?LinkId=2085155" (Join-Path $root "installer\ndp48-web.exe")

Write-Host "dist ready:" (Get-ChildItem $dist -Recurse | Measure-Object -Property Length -Sum).Sum
