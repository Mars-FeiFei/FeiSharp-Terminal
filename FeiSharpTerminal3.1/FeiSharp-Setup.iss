#define MyAppName "FeiSharp"
#define MyAppVersion "11.0"
[Setup]
AppId={{E85F5375-AE86-4B7D-98A0-70B03EA0D350}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
DefaultDirName={autopf}\FeiSharp
DefaultGroupName=FeiSharp
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=feitools.github.io\feisharp
OutputBaseFilename=FeiSharp-Setup
Compression=lzma2
SolidCompression=yes
UninstallDisplayIcon={app}\feisharp.exe
[Files]
Source: "publish\installer\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "Samples\LanguageTour\*"; DestDir: "{app}\Samples\LanguageTour"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "docs\*.md"; DestDir: "{app}\docs"; Flags: ignoreversion
[Icons]
Name: "{group}\FeiSharp"; Filename: "{app}\feisharp.exe"; WorkingDir: "{userdocs}"
Name: "{group}\Uninstall FeiSharp"; Filename: "{uninstallexe}"
