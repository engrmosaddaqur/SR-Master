; SR Master Windows Installer Script (Inno Setup 6)
; Developer: Mosaddaq

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif

[Setup]
AppName=SR Master
AppVersion={#AppVersion}
AppPublisher=Mosaddaq
DefaultDirName={autopf}\SR Master
DefaultGroupName=SR Master
OutputDir=..\dist-installer
OutputBaseFilename=SRMaster-Setup-{#AppVersion}
Compression=lzma2/max
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
SetupIconFile=SRMaster\SRMaster.ico

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional icons:"

[Files]
Source: "..\publish\win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\SR Master"; Filename: "{app}\SRMaster.exe"
Name: "{autodesktop}\SR Master"; Filename: "{app}\SRMaster.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\SRMaster.exe"; Description: "Launch SR Master"; Flags: nowait postinstall skipifsilent
