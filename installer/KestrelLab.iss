; Kestrel Lab's installer (Inno Setup 6), built in CI from the packaged app: per user, no administrator rights, any
; folder the player picks (another drive included). Uninstalling removes the program and leaves the player's data
; folder (games, saves, settings) where it is.
; iscc /DAppVersion=0.3.0 /DBuild=174 /DSource=out\KestrelLab /DOutput=out installer\KestrelLab.iss

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef Build
  #define Build "0"
#endif
#ifndef Source
  #define Source "..\out\KestrelLab"
#endif
#ifndef Output
  #define Output "..\out"
#endif

[Setup]
AppId={{FDA45353-F383-4AED-8D76-AE87C830A8D3}
AppName=Kestrel Lab
AppVersion={#AppVersion} (build {#Build})
AppVerName=Kestrel Lab {#AppVersion} (build {#Build})
AppPublisher=Kestrel Lab
AppPublisherURL=https://github.com/kestrellab/kestrel-windows
AppSupportURL=https://github.com/kestrellab/kestrel-windows/issues
AppUpdatesURL=https://github.com/kestrellab/kestrel-windows/releases
DefaultDirName={autopf}\Kestrel Lab
DefaultGroupName=Kestrel Lab
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
LicenseFile=..\LICENSE
SetupIconFile=..\src\Kestrel\Assets\kestrel.ico
UninstallDisplayIcon={app}\KestrelLab.exe
OutputDir={#Output}
OutputBaseFilename=KestrelLab-{#AppVersion}-build{#Build}-setup
Compression=lzma2/fast
SolidCompression=no
WizardStyle=modern
CloseApplications=yes

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"

[Files]
Source: "{#Source}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Kestrel Lab"; Filename: "{app}\KestrelLab.exe"
Name: "{autodesktop}\Kestrel Lab"; Filename: "{app}\KestrelLab.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\KestrelLab.exe"; Description: "Open Kestrel Lab"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; Only what the program folder itself gathers; the data folder is the player's and stays.
Type: filesandordirs; Name: "{app}\cores\*.tmp"
