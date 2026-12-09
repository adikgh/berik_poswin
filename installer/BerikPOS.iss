; Berik POS офлайн касса — Inno Setup 6 орнатқышы
; Жинау: iscc /DAppVer=1.0.0 installer\BerikPOS.iss  (алдымен build\prepare.ps1)

#ifndef AppVer
  #define AppVer "1.0.0"
#endif

[Setup]
AppId={{6F1B2C8E-4E7A-4B7E-9C1E-4A1D2E3F5B6C}
AppName=Berik POS
AppVersion={#AppVer}
AppPublisher=Berik
DefaultDirName={sd}\BerikPOS
DisableDirPage=yes
DefaultGroupName=Berik POS
DisableProgramGroupPage=yes
OutputDir=..\out
OutputBaseFilename=BerikPOS-Setup-{#AppVer}
Compression=lzma2/ultra64
SolidCompression=yes
; 32-бит программа: Windows 7/8/10/11, 32-бит те 64-бит те
MinVersion=6.1sp1
PrivilegesRequired=admin
; Программа өзі жаңартқанда /CURRENTUSER береді: C:\BerikPOS папкасына Users жаза алады, сондықтан әкімші рұқсаты (UAC) керек емес.
; Сәтсіз болса, программа әкімші рұқсатымен қайта іске қосады (Updater.cs). Мұндай жаңартуда өшіру жазбасы мен белгішелер өзгермейді.
PrivilegesRequiredOverridesAllowed=commandline
Uninstallable=IsAdminInstallMode
SetupIconFile=..\src\BerikPOS\app.ico
UninstallDisplayIcon={app}\BerikPOS.exe
CloseApplications=yes
RestartApplications=no
WizardStyle=modern
; Касса дизайнындағы суреттер (жасыл, Berik белгісі); Inno экран масштабына қарай керек өлшемін өзі таңдайды
WizardImageFile=img\wizard100.bmp,img\wizard125.bmp,img\wizard150.bmp,img\wizard175.bmp,img\wizard200.bmp,img\wizard225.bmp,img\wizard250.bmp
WizardSmallImageFile=img\small100.bmp,img\small125.bmp,img\small150.bmp,img\small175.bmp,img\small200.bmp,img\small225.bmp,img\small250.bmp
WizardImageStretch=no
DisableWelcomePage=no
DisableReadyPage=yes
AppPublisherURL=https://berik.gprog.kz

[Languages]
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"

; Орнатқыш мәтіндері қазақша (Inno-да қазақ тілі жоқ, сондықтан орыс тілінің үстінен жазамыз)
[Messages]
SetupAppTitle=Berik POS орнату
SetupWindowTitle=Berik POS орнату
WelcomeLabel1=Berik POS-қа қош келдіңіз
WelcomeLabel2=Компьютерге Berik POS кассасы орнатылады: интернетсіз де сатады, интернет келгенде өзі серверге жүктейді.%n%nОрнатар алдында басқа программаларды жабыңыз.
ButtonBack=< Артқа
ButtonNext=Әрі қарай >
ButtonInstall=Орнату
ButtonCancel=Бас тарту
ButtonFinish=Дайын
ButtonYes=Иә
ButtonNo=Жоқ
ExitSetupTitle=Орнатудан шығу
ExitSetupMessage=Орнату әлі біткен жоқ. Қазір шықсаңыз, программа орнатылмайды.%n%nОрнатуды кейін қайта бастай аласыз.%n%nШығасыз ба?
WizardSelectTasks=Қосымша
SelectTasksDesc=Тағы не істейміз?
SelectTasksLabel2=Керегін белгілеп, «Әрі қарай» басыңыз.
WizardReady=Орнатуға дайын
ReadyLabel1=Berik POS орнатуға дайын.
ReadyLabel2a=«Орнату» басыңыз.
WizardPreparing=Дайындалуда
PreparingDesc=Berik POS орнатуға дайындалуда.
WizardInstalling=Орнатылуда
InstallingLabel=Berik POS орнатылуда, біраз күтіңіз.
StatusExtractFiles=Файлдар көшірілуде...
StatusCreateIcons=Белгішелер жасалуда...
StatusRunProgram=Аяқталуда...
FinishedHeadingLabel=Berik POS орнатылды
FinishedLabelNoIcons=Berik POS компьютерге орнатылды.
FinishedLabel=Berik POS компьютерге орнатылды. Жұмыс үстеліндегі белгішеден ашасыз.
ClickFinish=«Дайын» басыңыз.
SetupLdrStartupMessage=Berik POS орнатылады. Жалғастырамыз ба?

[Tasks]
Name: "desktopicon"; Description: "Жұмыс үстеліне белгіше қою"; GroupDescription: "Белгіше:"

[Dirs]
; Программа өз папкасына жаза алуы керек (db.php, иконкалар)
Name: "{app}"; Permissions: users-modify; Check: IsAdminInstallMode
Name: "{commonappdata}\BerikPOS"; Permissions: users-modify; Check: IsAdminInstallMode

[Files]
Source: "..\dist\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "MicrosoftEdgeWebview2Setup.exe"; DestDir: "{tmp}"; Flags: deleteafterinstall; Check: NeedWebView2
; VC++ runtime программа папкасында да қалады: PHP ашылмаса программа оны өзі қайта орнатады (v1.0.27)
Source: "vc_redist.x86.exe"; DestDir: "{app}\redist"; Flags: ignoreversion
Source: "ndp48-web.exe"; DestDir: "{tmp}"; Flags: deleteafterinstall; Check: NeedNet48

[Icons]
Name: "{group}\Berik POS"; Filename: "{app}\BerikPOS.exe"; Check: IsAdminInstallMode
Name: "{autodesktop}\Berik POS"; Filename: "{app}\BerikPOS.exe"; Tasks: desktopicon; Check: IsAdminInstallMode

[Run]
Filename: "{tmp}\ndp48-web.exe"; Parameters: "/q /norestart"; StatusMsg: ".NET Framework 4.8 орнатылуда (интернет керек, бірнеше минут)..."; Check: NeedNet48; Flags: waituntilterminated
Filename: "{app}\redist\vc_redist.x86.exe"; Parameters: "/install /quiet /norestart"; StatusMsg: "Visual C++ runtime орнатылуда..."; Check: NeedVC; Flags: waituntilterminated
Filename: "{tmp}\MicrosoftEdgeWebview2Setup.exe"; Parameters: "/silent /install"; StatusMsg: "WebView2 орнатылуда..."; Check: NeedWebView2; Flags: waituntilterminated
Filename: "{app}\BerikPOS.exe"; Description: "Berik POS ашу"; Flags: nowait postinstall skipifsilent
; Жаңартудан кейін (/SILENT) программа өзі ашылады
Filename: "{app}\BerikPOS.exe"; Flags: nowait runasoriginaluser; Check: WizardSilent

[UninstallDelete]
Type: files; Name: "{app}\www\site\config\db.php"

[Code]
function NeedWebView2: Boolean;
var v: String;
begin
  // Windows 7/8/8.1: жаңа WebView2 орнамайды, программа ішіндегі 109 нұсқасын қолданады
  if GetWindowsVersion < $0A000000 then begin Result := False; exit; end;
  // 32-бит орнатқыш: 64-бит Windows-та HKLM\SOFTWARE өзі WOW6432Node-қа бағытталады
  Result := not (RegQueryStringValue(HKLM, 'SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', v) and (v <> '') and (v <> '0.0.0.0'))
        and not (RegQueryStringValue(HKCU, 'Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', v) and (v <> '') and (v <> '0.0.0.0'));
end;

function NeedVC: Boolean;
var n, m: Cardinal;
begin
  // PHP 8.2 (vs16) кемінде 14.29 runtime керек; ескі VC++ 2015 (14.0) тұрса да Installed=1 болады,
  // сондықтан тек Installed емес, нұсқасын да тексереміз (2026-12-07: клиент компьютерінде PHP ашылмады)
  Result := True;
  if RegQueryDWordValue(HKLM, 'SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x86', 'Installed', n) and (n = 1) then
    if RegQueryDWordValue(HKLM, 'SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x86', 'Minor', m) then
      Result := m < 30;
end;

function NeedNet48: Boolean;
var n: Cardinal;
begin
  Result := not (RegQueryDWordValue(HKLM, 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full', 'Release', n) and (n >= 528040));
end;

// Әкімші рұқсатынсыз жаңартуда (/CURRENTUSER) VC++/.NET/WebView2 орнату мүмкін емес: керек болса тоқтаймыз,
// программа сонда әкімші рұқсатымен қайта іске қосады
function InitializeSetup: Boolean;
begin
  Result := True;
  if not IsAdminInstallMode then
    if NeedVC or NeedNet48 or NeedWebView2 or not DirExists(ExpandConstant('{sd}\BerikPOS')) then
    begin
      Log('Non-admin update is not possible here, admin install needed');
      Result := False;
    end;
end;

// Жаңартар алдында ескі программаны жабу (база дұрыс жабылуы үшін ол өзі тоқтатады)
function PrepareToInstall(var NeedsRestart: Boolean): String;
var rc: Integer;
begin
  Exec('taskkill', '/IM BerikPOS.exe', '', SW_HIDE, ewWaitUntilTerminated, rc);
  Sleep(4000);
  Result := '';
end;
