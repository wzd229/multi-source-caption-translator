#ifndef BundleDir
  #error BundleDir is required
#endif
#ifndef OutputPath
  #define OutputPath "."
#endif
[Setup]
AppId={{A6E294DD-372D-4F1D-969B-ED546C6C68AB}
AppName=多源字幕时间轴助手
AppVersion=0.7.0
AppPublisher=wzd229
DefaultDirName={localappdata}\Programs\MultiSourceCaptionTranslator
DefaultGroupName=多源字幕时间轴助手
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22000
OutputDir={#OutputPath}
OutputBaseFilename=MultiSourceCaptionTranslator-0.7.0-Setup-x64
Compression=lzma2/fast
SolidCompression=yes
WizardStyle=modern
SetupIconFile={#BundleDir}\assets\mea-sakuna.ico
UninstallDisplayIcon={app}\WzdCaptions.exe
LicenseFile={#BundleDir}\LICENSE
DisableProgramGroupPage=yes
CloseApplications=no
RestartApplications=no
[Languages]
Name: chinese; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
[Tasks]
Name: desktopicon; Description: "创建桌面快捷方式"; Flags: unchecked
[Files]
Source: "{#BundleDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
[Icons]
Name: "{group}\多源字幕时间轴助手"; Filename: "{app}\WzdCaptions.exe"; WorkingDir: "{app}"; IconFilename: "{app}\assets\mea-sakuna.ico"
Name: "{userdesktop}\多源字幕时间轴助手"; Filename: "{app}\WzdCaptions.exe"; WorkingDir: "{app}"; IconFilename: "{app}\assets\mea-sakuna.ico"; Tasks: desktopicon
[Run]
Filename: "{app}\WzdCaptions.exe"; Description: "打开多源字幕时间轴助手"; Flags: nowait postinstall skipifsilent unchecked
