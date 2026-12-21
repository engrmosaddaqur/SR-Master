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
AppMutex=Local\SRMaster_SingleInstance_Mutex
CloseApplications=yes

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional icons:"
Name: "autostart"; Description: "Keep SR Master running in the system tray at Windows startup"; GroupDescription: "Background mode:"

[Files]
Source: "..\publish\win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\SR Master"; Filename: "{app}\SRMaster.exe"
Name: "{autodesktop}\SR Master"; Filename: "{app}\SRMaster.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "SRMaster"; ValueData: """{app}\SRMaster.exe"" --tray"; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\SRMaster.exe"; Description: "Launch SR Master"; Flags: nowait postinstall skipifsilent
