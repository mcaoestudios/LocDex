{ Shared artwork and native, keyboard-accessible setup controls. }
var
  BackendPage: TWizardPage;
  Intro, Folders: TPanel;
  BackendEdit: array[0..1] of TNewEdit;
  BackendState: array[0..1] of TNewStaticText;
  Original: array[0..1] of String;
  SkipFolders: TNewButton;
  UnitWidth, UnitHeight: Integer;

function MulDiv(A, B, C: Integer): Integer;
  external 'MulDiv@kernel32.dll stdcall';
function WindowDpi(Wnd: HWND): Integer;
  external 'GetDpiForWindow@user32.dll stdcall';
function WorkArea(Action, Param: Integer; var Area: TRect; Update: Integer): Boolean;
  external 'SystemParametersInfoW@user32.dll stdcall';
function EditHint(Wnd: HWND; Msg, Show: Integer; Text: String): Integer;
  external 'SendMessageW@user32.dll stdcall';

function X(N: Integer): Integer;
begin
  Result := MulDiv(N,UnitWidth,543);
end;

function Y(N: Integer): Integer;
begin
  Result := MulDiv(N,UnitHeight,620);
end;

function BackendName(I: Integer): String;
begin
  if I=0 then Result := 'Basalt' else Result := 'Strata';
end;

function HasServer(I: Integer; Path: String): Boolean;
var
  Base: String;
begin
  Base := AddBackslash(Path);
  if I=0 then
    Result := FileExists(Base+'basalt.exe') or FileExists(Base+'bin\basalt.exe')
  else begin
    Result := FileExists(Base+'Strata.exe') or FileExists(Base+'strata-desktop.exe') or
      (FileExists(Base+'serve\server.py') and (FileExists(Base+'python\python.exe') or FileExists(Base+'.venv\Scripts\python.exe')));
    if not Result then begin
      Base := Base+'terminal\current\';
      Result := FileExists(Base+'serve\server.py') and (FileExists(Base+'python\python.exe') or FileExists(Base+'.venv\Scripts\python.exe'));
    end;
  end;
end;

function ValidBackend(I: Integer; Path: String): Boolean;
var
  F: TFindRec;
  V: String;
  Count: Integer;
  Version: Int64;
begin
  Result := False;
  if (Length(Path)<3) or (Copy(Path,2,2)<>':\') or (GetDriveType(Copy(Path,1,3))<>3) or not DirExists(Path) then exit;
  Path := AddBackslash(Path);
  Result := HasServer(I,Path) or HasServer(I,Path+'current');
  if Result then exit;
  Count := 0;
  if FindFirst(Path+'*',F) then try
    repeat
      if (F.Attributes and FILE_ATTRIBUTE_DIRECTORY)<>0 then begin
        Count := Count+1;
        V := F.Name;
        if Pos(Lowercase(BackendName(I))+'-',Lowercase(V))=1 then Delete(V,1,Length(BackendName(I))+1);
        if Copy(V,1,1)='v' then Delete(V,1,1);
        if (Pos('.',V)>1) and StrToVersion(V,Version) and HasServer(I,Path+F.Name) then begin
          Result := True;
          exit;
        end;
      end;
    until (Count>=102) or not FindNext(F);
  finally
    FindClose(F);
  end;
end;

function DetectBackend(I: Integer): String;
var
  Name, Root: String;
  D: Integer;
begin
  Name := BackendName(I);
  Result := GetEnv(Uppercase(Name)+'_HOME');
  if ValidBackend(I,Result) then exit;
  Result := GetEnv(Uppercase(Name)+'_DATA_DIR');
  if ValidBackend(I,Result) then exit;
  Result := ExpandConstant('{localappdata}\')+Name;
  if ValidBackend(I,Result) then exit;
  Result := ExpandConstant('{localappdata}\Programs\')+Name;
  if ValidBackend(I,Result) then exit;
  Result := ExpandConstant('{commonpf64}\')+Name;
  if ValidBackend(I,Result) then exit;
  Result := GetEnv('USERPROFILE')+'\'+Name;
  if ValidBackend(I,Result) then exit;
  for D := 65 to 90 do begin
    Root := Chr(D)+':\';
    if GetDriveType(Root)=3 then begin
      Result := Root+'AI\'+Name;
      if ValidBackend(I,Result) then exit;
    end;
  end;
  Result := '';
end;

procedure BackendStatus(Sender: TObject);
var
  I: Integer;
  Path: String;
begin
  I := TNewEdit(Sender).Tag;
  Path := Trim(BackendEdit[I].Text);
  BackendState[I].Font.Color := $786B68;
  if Path='' then BackendState[I].Caption := 'Not detected'
  else if ValidBackend(I,Path) then begin
    BackendState[I].Caption := 'Detected';
    BackendState[I].Font.Color := $5F8310;
  end else begin
    BackendState[I].Caption := 'Check folder';
    BackendState[I].Font.Color := $3342A1;
  end;
end;

procedure BrowseBackend(Sender: TObject);
var
  I: Integer;
  Path: String;
begin
  I := TNewButton(Sender).Tag;
  Path := Trim(BackendEdit[I].Text);
  if BrowseForFolder('Choose the '+BackendName(I)+' installation folder',Path,False) then begin
    BackendEdit[I].Text := Path;
    BackendStatus(BackendEdit[I]);
  end;
end;

function ValidateBackendFolders(): Boolean;
var
  I: Integer;
  Path: String;
begin
  Result := False;
  for I := 0 to 1 do begin
    Path := Trim(BackendEdit[I].Text);
    if (Path<>'') and not ValidBackend(I,Path) then begin
      SuppressibleMsgBox('Choose the folder containing '+BackendName(I)+' or clear this field to set it up later in Settings > Models.',mbError,MB_OK,IDOK);
      exit;
    end;
  end;
  Result := True;
end;

procedure SkipBackendFolders(Sender: TObject);
begin
  BackendEdit[0].Text := '';
  BackendEdit[1].Text := '';
  WizardForm.NextButton.OnClick(WizardForm.NextButton);
end;

procedure SaveBackendFolders();
var
  Lines: TArrayOfString;
  I: Integer;
begin
  { Keep automatic discovery dynamic. Only an explicit change overrides it on first launch. }
  SetArrayLength(Lines,2);
  for I := 0 to 1 do
    if CompareText(Trim(BackendEdit[I].Text),Original[I])<>0 then Lines[I] := Trim(BackendEdit[I].Text);
  if (Lines[0]='') and (Lines[1]='') then exit;
  if not SaveStringsToUTF8File(ExpandConstant('{app}\LocDex.backends.txt'),Lines,False) then
    RaiseException('Could not save the backend folders. You can choose them later in Settings > Models.');
end;

function Panel(Host: TWinControl; L,T,W,H: Integer; Background: TColor): TPanel;
begin
  Result := TPanel.Create(WizardForm);
  Result.Parent := Host;
  Result.BevelOuter := bvNone;
  Result.ParentBackground := False;
  Result.Color := Background;
  Result.SetBounds(L,T,W,H);
end;

function CopyText(Host: TWinControl; L,T,W,H,Size: Integer; Bold: Boolean; Ink: TColor; Value: String): TNewStaticText;
begin
  Result := TNewStaticText.Create(WizardForm);
  Result.Parent := Host;
  Result.AutoSize := False;
  Result.WordWrap := True;
  Result.Font.Name := 'Segoe UI';
  Result.Font.Height := -Y(Size);
  if Bold then Result.Font.Style := [fsBold];
  Result.Font.Color := Ink;
  Result.SetBounds(X(L),Y(T),X(W),Y(H));
  Result.Caption := Value;
end;

procedure FolderRow(I, Top: Integer);
var
  Browse: TNewButton;
begin
  CopyText(Folders,45,Top,312,27,16,True,$241B19,BackendName(I)+' installation folder');
  BackendState[I] := CopyText(Folders,356,Top+1,142,25,14,False,$786B68,'');
  BackendState[I].Alignment := taRightJustify;
  BackendEdit[I] := TNewEdit.Create(WizardForm);
  BackendEdit[I].Parent := Folders;
  BackendEdit[I].Tag := I;
  BackendEdit[I].Font.Height := -Y(15);
  BackendEdit[I].SetBounds(X(45),Y(Top+34),X(341),Y(36));
  Original[I] := DetectBackend(I);
  BackendEdit[I].Text := ExpandConstant('{param:'+Uppercase(BackendName(I))+'DIR|}');
  if BackendEdit[I].Text='' then BackendEdit[I].Text := Original[I];
  EditHint(BackendEdit[I].Handle,$1501,1,ExpandConstant('{commonpf64}\')+BackendName(I));
  BackendEdit[I].OnExit := @BackendStatus;
  BackendStatus(BackendEdit[I]);
  Browse := TNewButton.Create(WizardForm);
  Browse.Parent := Folders;
  Browse.Tag := I;
  Browse.Caption := 'Browse...';
  Browse.SetBounds(X(398),Y(Top+31),X(100),Y(32));
  Browse.OnClick := @BrowseBackend;
end;

procedure SetupFeaturePages();
var
  Picture: TBitmapImage;
  Note: TPanel;
  Dpi, Rail, W, H, Footer: Integer;
  Area: TRect;
begin
  Dpi := WindowDpi(WizardForm.Handle);
  H := MulDiv(620,Dpi,96);
  W := MulDiv(952,Dpi,96);
  if WorkArea(48,0,Area,0) then begin
    if H>Area.Bottom-Area.Top-MulDiv(60,Dpi,96) then H := Area.Bottom-Area.Top-MulDiv(60,Dpi,96);
    if W>Area.Right-Area.Left-20 then W := Area.Right-Area.Left-20;
  end;
  Rail := MulDiv(409,H,620);
  if Rail>MulDiv(409,W,952) then Rail := MulDiv(409,W,952);
  UnitWidth := W-Rail;
  UnitHeight := H;
  Footer := Y(76);
  WizardForm.ClientWidth := W;
  WizardForm.ClientHeight := H;
  WizardForm.OuterNotebook.SetBounds(Rail,0,UnitWidth,H-Footer);
  WizardForm.Bevel.SetBounds(Rail,H-Footer,UnitWidth,2);
  WizardForm.WizardBitmapImage.Visible := False;
  WizardForm.WizardBitmapImage2.Visible := False;
  WizardForm.FinishedHeadingLabel.SetBounds(X(42),Y(34),X(458),Y(86));
  WizardForm.FinishedLabel.SetBounds(X(43),Y(126),X(456),Y(290));
  WizardForm.RunList.Left := X(43);
  WizardForm.RunList.Width := X(456);
  WizardForm.CancelButton.SetBounds(Rail+X(410),Y(564),X(100),Y(36));
  WizardForm.NextButton.SetBounds(Rail+X(299),Y(564),X(100),Y(36));
  WizardForm.BackButton.SetBounds(Rail+X(203),Y(564),X(85),Y(36));
  ExtractTemporaryFile('SetupPanel.png');
  Picture := TBitmapImage.Create(WizardForm);
  Picture.Parent := WizardForm;
  Picture.SetBounds(0,0,Rail,H);
  Picture.Stretch := True;
  Picture.PngImage.LoadFromFile(ExpandConstant('{tmp}\SetupPanel.png'));
  Intro := Panel(WizardForm,Rail,0,UnitWidth,H-Footer,clWhite);
  CopyText(Intro,44,49,455,48,29,True,$241B19,'Welcome to LocDex');
  CopyText(Intro,45,100,453,66,16,False,$615451,'Install, update or repair your lightweight desktop workspace for local AI.');
  Panel(Intro,X(45),Y(174),X(453),1,$ECE5E5);
  CopyText(Intro,45,200,453,29,17,True,$241B19,'What''s included');
  CopyText(Intro,45,233,453,86,15,False,$534845,'The Windows desktop runtime, offline dictation with Whisper Base English and eight Kokoro voices for spoken conversations.');
  CopyText(Intro,45,326,453,29,17,True,$241B19,'What you''ll need');
  CopyText(Intro,45,359,453,78,15,False,$534845,'Install Basalt or Strata separately and configure a model. Web research uses Microsoft Edge WebView2.');
  Note := Panel(Intro,X(45),Y(451),X(453),Y(66),$FAF3F4);
  CopyText(Note,16,10,421,52,14,False,$534040,'Close LocDex before continuing. Setup keeps your existing chats and settings.');

  BackendPage := CreateCustomPage(wpWelcome,'Backend folders','Choose your local AI installations.');
  Folders := Panel(WizardForm,Rail,0,UnitWidth,H-Footer,clWhite);
  Folders.Visible := False;
  CopyText(Folders,44,32,456,46,28,True,$241B19,'Backend folders');
  CopyText(Folders,45,81,453,90,15,False,$615451,'You only need one backend. Grey paths are suggestions. Detected means setup found the launcher. Use Browse to select the program folder. Set model folders separately in LocDex.');
  FolderRow(0,177);
  FolderRow(1,275);
  Note := Panel(Folders,X(45),Y(383),X(453),Y(129),$FAF3F4);
  CopyText(Note,18,15,416,26,15,True,$522631,'When LocDex opens');
  CopyText(Note,18,44,416,82,14,False,$534040,'LocDex automatically checks common folders for Basalt and Strata. Go to Settings > Models to choose a backend, change folders or get a download link.');
  SkipFolders := TNewButton.Create(WizardForm);
  SkipFolders.Parent := WizardForm;
  SkipFolders.Caption := '&Skip for now';
  SkipFolders.SetBounds(Rail+X(44),Y(564),X(121),Y(36));
  SkipFolders.OnClick := @SkipBackendFolders;
  SkipFolders.Visible := False;
end;

procedure ShowFeaturePage(ID: Integer);
begin
  Intro.Visible := ID=wpWelcome;
  Folders.Visible := ID=BackendPage.ID;
  SkipFolders.Visible := Folders.Visible;
  WizardForm.OuterNotebook.Visible := not (Intro.Visible or Folders.Visible);
  if Folders.Visible then begin
    BackendStatus(BackendEdit[0]);
    BackendStatus(BackendEdit[1]);
  end;
end;
