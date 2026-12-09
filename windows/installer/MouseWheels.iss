#ifndef PublishDir
  #error Supply PublishDir with the self-contained Windows x64 publish directory.
#endif
#define AppExe "MouseWheels.exe"
#define AppVersion GetVersionNumbersString(AddBackslash(PublishDir) + AppExe)

[Setup]
AppId={{68F2DB87-2F59-4A09-86F8-9E41B6A22A51}
AppName=MouseWheels
AppVersion={#AppVersion}
VersionInfoVersion={#AppVersion}
DefaultDirName={localappdata}\Programs\MouseWheels
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
SetupArchitecture=x64
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22000
AppMutex=Local\MouseWheels
CloseApplications=no
UninstallDisplayName=MouseWheels
UninstallDisplayIcon={app}\{#AppExe}
SetupIconFile=..\app\Assets\MouseWheels.ico
OutputDir=..\..\dist\installer
OutputBaseFilename=MouseWheels-Setup-x64
WizardStyle=modern dynamic
Compression=lzma2
SolidCompression=yes

[Tasks]
Name: "startonlogin"; Description: "Start MouseWheels when I sign in"; GroupDescription: "Startup:"

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "MouseWheels"; ValueData: """{app}\{#AppExe}"" --startup"; Flags: uninsdeletevalue; Tasks: startonlogin
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "MouseWheels"; Flags: deletevalue dontcreatekey; Tasks: not startonlogin

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\..\LICENSE"; DestDir: "{app}"; DestName: "MouseWheels-LICENSE.txt"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\MouseWheels"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"

[Run]
Filename: "{app}\{#AppExe}"; Description: "Launch MouseWheels"; Flags: postinstall nowait skipifsilent
