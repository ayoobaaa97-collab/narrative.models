; narrative.models for Windows - per-user installer (no administrator rights).
; Built by release.ps1, which passes AppVersion, SourceDir, OutputDir and BuildLabel.
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\artifacts\publish"
#endif
#ifndef OutputDir
  #define OutputDir "..\artifacts"
#endif
#ifndef BuildLabel
  #define BuildLabel "internal-unsigned"
#endif

[Setup]
; Stable application ID: never change it, so upgrades replace the app and keep each user's data.
AppId={{6F2B8C41-7D1E-4C5A-9B3F-2E8A0D47C915}
AppName=narrative.models
AppVersion={#AppVersion}
AppVerName=narrative.models {#AppVersion}
AppPublisher=Narrative Design Studio
AppPublisherURL=https://narrative-model-library-trial.yobyob97.chatgpt.site/
AppComments=Studio asset library for Narrative Design Studio, Bahrain
VersionInfoVersion={#AppVersion}
VersionInfoCompany=Narrative Design Studio
VersionInfoDescription=narrative.models staff installer
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\narrative.models
UsePreviousAppDir=yes
DisableDirPage=auto
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22000
SetupIconFile=..\src\NarrativeModels.App\Assets\narrative-models.ico
UninstallDisplayIcon={app}\NarrativeModels.exe
UninstallDisplayName=narrative.models
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
CloseApplications=yes
OutputDir={#OutputDir}
OutputBaseFilename=narrative.models-{#AppVersion}-win-x64-{#BuildLabel}-setup

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\narrative.models"; Filename: "{app}\NarrativeModels.exe"; Comment: "Narrative Design Studio asset library"
Name: "{userdesktop}\narrative.models"; Filename: "{app}\NarrativeModels.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\NarrativeModels.exe"; Description: "Open narrative.models"; Flags: nowait postinstall skipifsilent

[Code]
// Normal upgrades never touch %LOCALAPPDATA%\NarrativeModels. Uninstall asks before erasing it.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var DataDir: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    DataDir := ExpandConstant('{localappdata}\NarrativeModels');
    if DirExists(DataDir) and not UninstallSilent then
      if MsgBox('Also erase your narrative.models workspace for this Windows account?' + #13#10#13#10 +
                'This permanently deletes your projects, quantities, notes, reviews and favourites, ' +
                'plus the downloaded catalogue and preview cache in:' + #13#10 + DataDir + #13#10#13#10 +
                'Export a backup first if you may need them. Choose No to keep them.',
                mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
        DelTree(DataDir, True, True, True);
  end;
end;
