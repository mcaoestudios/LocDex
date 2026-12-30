#ifndef PublishDirectory
#define PublishDirectory SourcePath + "\..\bin\public"
#endif
#define ProductVersion GetVersionNumbersString(PublishDirectory + "\LocDex.exe")
[Setup]
SourceDir=..
AppId=LocDex.Windows.Desktop
AppName=LocDex
AppVersion={#ProductVersion}
VersionInfoVersion={#ProductVersion}
AppPublisher=LocDex
DefaultDirName={localappdata}\Programs\LocDex
DefaultGroupName=LocDex
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
SetupIconFile=Assets\LocDex.ico
UninstallDisplayIcon={app}\LocDex.exe
WizardStyle=modern
WizardResizable=no
WizardSizePercent=100
DisableWelcomePage=no
DisableDirPage=auto
Compression=lzma2
SolidCompression=yes
MinVersion=10.0.19041
CloseApplications=no
RestartApplications=no
#ifdef TestSetup
OutputDir=bin\setup-test
OutputBaseFilename=LocDex-Setup-Test
CreateUninstallRegKey=no
UsePreviousAppDir=no
UsePreviousTasks=no
#else
OutputDir=installer
OutputBaseFilename=LocDex-Setup-x64
AppMutex=Local\LocDex.UI
#endif

[Messages]
SetupWindowTitle=LocDex Setup
ButtonNext=&Next
ButtonBack=&Back
WelcomeLabel1=Welcome to LocDex
WelcomeLabel2=Install, update or repair your lightweight desktop workspace for local AI.
[Files]
Source: "Assets\SetupPanel.png"; Flags: dontcopy
Source: "{#PublishDirectory}\*"; Excludes: "*.xml,*.pdb,ggml-base.en-q5_1.bin"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#PublishDirectory}\Assets\ggml-base.en-q5_1.bin"; DestDir: "{app}\Assets"; Flags: ignoreversion solidbreak

#ifndef TestSetup
[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked
Name: "startup"; Description: "Start LocDex when I sign in"; Flags: unchecked
Name: "sandbox"; Description: "Install or repair the optional Windows sandbox for Code tools (downloads a verified package if missing)"; Flags: unchecked

[Icons]
Name: "{userprograms}\LocDex"; Filename: "{app}\LocDex.exe"; WorkingDir: "{app}"
Name: "{userdesktop}\LocDex"; Filename: "{app}\LocDex.exe"; WorkingDir: "{app}"; Tasks: desktopicon
Name: "{userstartup}\LocDex"; Filename: "{app}\LocDex.exe"; WorkingDir: "{app}"; Tasks: startup

[Run]
Filename: "{app}\LocDex.exe"; Description: "Open LocDex"; Flags: postinstall nowait skipifsilent; Check: CanLaunch
#endif

[UninstallDelete]
Type: files; Name: "{app}\LocDex.pc.txt"
Type: files; Name: "{app}\LocDex.codex.txt"
Type: files; Name: "{app}\LocDex.claude.txt"
Type: files; Name: "{app}\LocDex.imports.txt"
Type: files; Name: "{app}\LocDex.backends.txt"

[Code]
var
  MemoryPage: TInputDirWizardPage;
  CodexPage: TWizardPage;
  CodexPath, ClaudePath: TNewEdit;
  ImportCodex, ImportClaude: TNewCheckBox;
  ExportsPage: TInputFileWizardPage;
  RestartReason, SensorReport, SandboxReport, GitReport, RuntimeReport: String;

function CanLaunch(): Boolean;
begin
  Result := RestartReason = '';
end;

function GetCustomSetupExitCode(): Integer;
begin
  Result := 0;
  if not CanLaunch() then Result := 3010;
end;

procedure Progress(const Status, Detail: String);
begin
  WizardForm.StatusLabel.Caption := Status;
  WizardForm.FilenameLabel.Caption := Detail;
  WizardForm.Update;
  Log(Status + ' ' + Detail);
end;

function GetDriveType(Root: String): Integer;
  external 'GetDriveTypeW@kernel32.dll stdcall';

#include "SetupPages.iss"

function HasHistory(Folder: String): Boolean;
begin
  Result := (Length(Folder) >= 3) and (Copy(Folder,2,2) = ':\') and
    FileExists(AddBackslash(Folder) + 'state_5.sqlite') and
    FileExists(AddBackslash(Folder) + 'thread_history_1.sqlite');
end;

function HasClaude(Folder: String): Boolean;
begin
  Result := (Length(Folder)>=3) and (Copy(Folder,2,2)=':\') and DirExists(AddBackslash(Folder)+'projects');
end;

procedure BrowseHistory(Sender: TObject);
var
  Folder: String;
  Field: TNewEdit;
begin
  if TNewButton(Sender).Tag=1 then Field := ClaudePath else Field := CodexPath;
  Folder := Field.Text;
  if BrowseForFolder('Choose a .codex or .claude history folder',Folder,False) then
  begin
    if (Field=ClaudePath) and (CompareText(ExtractFileName(Folder),'projects')=0) then Folder := ExtractFileDir(Folder);
    Field.Text := Folder;
  end;
end;

procedure HistoryRow(Name, Folder: String; Y, Index: Integer; var Field: TNewEdit; var Opt: TNewCheckBox);
var
  Browse: TNewButton;
begin
  Opt := TNewCheckBox.Create(CodexPage);
  Opt.Parent := CodexPage.Surface;
  Opt.Top := ScaleY(Y);
  Opt.Width := CodexPage.SurfaceWidth;
  Opt.Caption := 'Import '+Name+' history on first launch';
  Browse := TNewButton.Create(CodexPage);
  Browse.Parent := CodexPage.Surface;
  Browse.Caption := 'Browse...';
  Browse.Width := ScaleX(85);
  Browse.Height := ScaleY(24);
  Browse.Left := CodexPage.SurfaceWidth-Browse.Width;
  Browse.Top := Opt.Top+ScaleY(23);
  Browse.Tag := Index;
  Browse.OnClick := @BrowseHistory;
  Field := TNewEdit.Create(CodexPage);
  Field.Parent := CodexPage.Surface;
  Field.Width := Browse.Left-ScaleX(8);
  Field.Top := Browse.Top+ScaleY(1);
  Field.Text := Folder;
end;

procedure SetupCodexPage();
var
  Lines: TArrayOfString;
  Folder: String;
  Info: TNewStaticText;
begin
  CodexPage := CreateCustomPage(MemoryPage.ID,'Local coding history (optional)',
    'Check the detected folders or browse to your .codex and .claude folders.');
  Folder := '';
  if LoadStringsFromFile(AddBackslash(WizardDirValue)+'LocDex.codex.txt',Lines) then
    if GetArrayLength(Lines)>0 then Folder := Lines[0];
  if not HasHistory(Folder) then Folder := GetEnv('CODEX_HOME');
  if not HasHistory(Folder) then Folder := AddBackslash(GetEnv('USERPROFILE'))+'.codex';
  if not HasHistory(Folder) then Folder := '';
  if ExpandConstant('{param:CODEXDIR|}')<>'' then Folder := ExpandConstant('{param:CODEXDIR|}');
  HistoryRow('Codex',Folder,0,0,CodexPath,ImportCodex);
  Folder := '';
  if LoadStringsFromFile(AddBackslash(WizardDirValue)+'LocDex.claude.txt',Lines) then
    if GetArrayLength(Lines)>0 then Folder := Lines[0];
  if not HasClaude(Folder) then Folder := GetEnv('CLAUDE_CONFIG_DIR');
  if not HasClaude(Folder) then Folder := AddBackslash(GetEnv('USERPROFILE'))+'.claude';
  if not HasClaude(Folder) then Folder := '';
  if ExpandConstant('{param:CLAUDEDIR|}')<>'' then Folder := ExpandConstant('{param:CLAUDEDIR|}');
  HistoryRow('Claude Code',Folder,65,1,ClaudePath,ImportClaude);
  Info := TNewStaticText.Create(CodexPage);
  Info.Parent := CodexPage.Surface;
  Info.AutoSize := False;
  Info.WordWrap := True;
  Info.Top := ScaleY(132);
  Info.Width := CodexPage.SurfaceWidth;
  Info.Height := CodexPage.SurfaceHeight-Info.Top;
  if (Folder='') and (CodexPath.Text='') then Info.Caption := 'No history folders detected. '
  else if Folder='' then Info.Caption := 'Claude Code history was not detected. '
  else if CodexPath.Text='' then Info.Caption := 'Codex history was not detected. '
  else Info.Caption := '';
  Info.Caption := Info.Caption + 'Leave a folder blank to skip it. You can add folders any time after installation in Settings > Imports && migration. LocDex asks before copying selected histories.';
  ExportsPage := CreateInputFilePage(CodexPage.ID,'Chat exports (optional)',
    'Choose a downloaded export ZIP or conversations JSON file.',
    'LocDex will ask before importing these files on first launch. Leave either field blank to skip it.');
  ExportsPage.Add('ChatGPT','Chat exports|*.zip;*.json|All files|*.*','.zip');
  ExportsPage.Add('Claude','Chat exports|*.zip;*.json|All files|*.*','.zip');
#ifdef TestSetup
  ImportClaude.Checked := ExpandConstant('{param:TESTCLAUDE|}')='1';
  ExportsPage.Values[1] := ExpandConstant('{param:TESTEXPORT|}');
#endif
end;

function HistoryError(): String;
begin
  Result := '';
  if Trim(CodexPath.Text)='' then ImportCodex.Checked := False;
  if Trim(ClaudePath.Text)='' then ImportClaude.Checked := False;
  if (Trim(CodexPath.Text)<>'') and not HasHistory(Trim(CodexPath.Text)) then
    Result := 'Select a .codex folder containing state_5.sqlite and thread_history_1.sqlite or clear the field to add it later.'
  else if (Trim(ClaudePath.Text)<>'') and not HasClaude(Trim(ClaudePath.Text)) then
    Result := 'Select a .claude folder containing projects or clear the field to add it later.';
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := HistoryError();
end;

procedure InitializeWizard();
var
  Lines: TArrayOfString;
  Folder: String;
begin
  SetupFeaturePages();
  Folder := ExpandConstant('{localappdata}\LocDex\Memory');
  if LoadStringsFromFile(AddBackslash(WizardDirValue) + 'LocDex.pc.txt', Lines) then
    if GetArrayLength(Lines)>0 then Folder := Lines[0];
  MemoryPage := CreateInputDirPage(wpSelectDir, 'Project memory on this PC',
    'Choose a private folder on a local fixed drive.',
    'LocDex stores learned preferences separately for each project. Enable learning in Settings under Memory. Changing folders leaves previous memories in place. Setup also checks this PC for available hardware sensors.',
    False, '');
  MemoryPage.Add('Automatic project memory folder');
  MemoryPage.Values[0] := ExpandConstant('{param:MEMORYDIR|}');
  if MemoryPage.Values[0] = '' then MemoryPage.Values[0] := Folder;
  SetupCodexPage();
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  Folder: String;
begin
  Result := True;
  if CurPageID = BackendPage.ID then
  begin
    Result := ValidateBackendFolders();
    exit;
  end;
  if CurPageID = CodexPage.ID then
  begin
    Result := HistoryError()='';
    if not Result then SuppressibleMsgBox(HistoryError(), mbError, MB_OK, IDOK);
    exit;
  end;
  if CurPageID = ExportsPage.ID then
  begin
    Result := ((ExportsPage.Values[0]='') or FileExists(ExportsPage.Values[0])) and
      ((ExportsPage.Values[1]='') or FileExists(ExportsPage.Values[1]));
    if not Result then SuppressibleMsgBox('Select an existing export or leave the field blank.', mbError, MB_OK, IDOK);
    exit;
  end;
  if CurPageID <> MemoryPage.ID then exit;
  Folder := MemoryPage.Values[0];
  Result := (Length(Folder)>=3) and (Copy(Folder,2,2)=':\') and (GetDriveType(ExtractFileDrive(Folder)+'\')=3);
  if not Result then
    SuppressibleMsgBox('Choose a folder on a fixed local drive.', mbError, MB_OK, IDOK);
end;

procedure SandboxResult(Code: Integer);
begin
  case Code of
    0: SandboxReport := 'Code sandbox ready.';
    3010: RestartReason := 'Restart Windows to finish setting up the Code sandbox. Save your work and restart when convenient. Setup will not restart this PC.';
  else
    SandboxReport := 'Code sandbox setup failed. Check network access and script permissions, then run setup again.';
  end;
end;

function CompletionSummary(): String;
var
  Later: String;
begin
  Result := 'Memory folder ready. ' + SensorReport + #13#10 + GitReport + #13#10#13#10;
  if RuntimeReport<>'' then Result := Result + RuntimeReport + #13#10#13#10;
  Later := '';
  if not ImportCodex.Checked then Later := 'Codex';
  if not ImportClaude.Checked then
  begin
    if Later<>'' then Later := Later + ' and ';
    Later := Later + 'Claude Code';
  end;
  if Later<>'' then
    Result := Result + 'You can add ' + Later + ' history any time in Settings > Imports & migration. Choose a folder to import it immediately.' + #13#10#13#10;
  if SandboxReport <> '' then Result := Result + SandboxReport + #13#10#13#10;
  if CanLaunch() then Result := Result + 'No Windows restart is required for LocDex.'
  else Result := Result + RestartReason;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ResultCode: Integer;
  Lines: TArrayOfString;
begin
  if CurStep <> ssPostInstall then exit;
  Progress('Checking the memory folder, CPU, graphics and sensors...', 'Testing available readings without installing drivers.');
  if (not Exec(ExpandConstant('{app}\LocDex.exe'), '--setup-pc "' + AddBackslash(MemoryPage.Values[0]) + '."', '', SW_HIDE, ewWaitUntilTerminated, ResultCode)) or (ResultCode <> 0) then
    RaiseException('PC setup failed. Check the project memory folder is writable and run setup again.');
  SensorReport := 'Open the monitor to check hardware readings.';
  SaveBackendFolders();
  SetArrayLength(Lines, 1);
  Lines[0] := Trim(CodexPath.Text);
  if not SaveStringsToUTF8File(ExpandConstant('{app}\LocDex.codex.txt'), Lines, False) then
    RaiseException('Could not save the Codex history location. Run setup again.');
  Lines[0] := Trim(ClaudePath.Text);
  if not SaveStringsToUTF8File(ExpandConstant('{app}\LocDex.claude.txt'),Lines,False) then
    RaiseException('Could not save the Claude Code location.');
  if ImportCodex.Checked or ImportClaude.Checked or (ExportsPage.Values[0]<>'') or (ExportsPage.Values[1]<>'') then
  begin
    SetArrayLength(Lines,4);
    Lines[0] := '';
    Lines[1] := '';
    if ImportCodex.Checked then Lines[0] := Trim(CodexPath.Text);
    if ImportClaude.Checked then Lines[1] := Trim(ClaudePath.Text);
    Lines[2] := ExportsPage.Values[0];
    Lines[3] := ExportsPage.Values[1];
    if not SaveStringsToUTF8File(ExpandConstant('{app}\LocDex.imports.txt'),Lines,False) then
      RaiseException('Could not save first launch imports.');
  end;
  if LoadStringsFromFile(ExpandConstant('{app}\LocDex.pc.txt'), Lines) then
  begin
    if GetArrayLength(Lines)>=4 then SensorReport := Lines[GetArrayLength(Lines)-2];
    if GetArrayLength(Lines)>=5 then GitReport := Lines[GetArrayLength(Lines)-3];
    if GetArrayLength(Lines)>=6 then
      if Pos('Missing: ', Lines[GetArrayLength(Lines)-4])=1 then
        RuntimeReport := Lines[GetArrayLength(Lines)-4];
  end;
#ifdef TestSetup
  if ExpandConstant('{param:TESTSANDBOX|}') <> '' then
    SandboxResult(StrToIntDef(ExpandConstant('{param:TESTSANDBOX|}'), 1));
#else
  if WizardIsTaskSelected('sandbox') then
  begin
    Progress('Installing or repairing the Code sandbox...', 'Checking the package and downloading it if necessary.');
    if Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'), '-NoProfile -NonInteractive -File "' + ExpandConstant('{app}\Install-Sandbox.ps1') + '"', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
      SandboxResult(ResultCode)
    else SandboxResult(1);
  end;
#endif

  Log(CompletionSummary());
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  ShowFeaturePage(CurPageID);
  if CurPageID <> wpFinished then exit;
  WizardForm.FinishedLabel.Caption := CompletionSummary();
  WizardForm.FinishedLabel.AdjustHeight;
  WizardForm.RunList.Top := WizardForm.FinishedLabel.Top + WizardForm.FinishedLabel.Height + ScaleY(12);
  WizardForm.RunList.Height := WizardForm.FinishedPage.ClientHeight - WizardForm.RunList.Top;
end;
