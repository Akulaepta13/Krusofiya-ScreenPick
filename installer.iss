[Setup]
AppId=Krusofiya.ScreenPick
AppName=Krusofiya ScreenPick
AppVersion=1.1.10
AppPublisher=Krusofiya
AppPublisherURL=https://github.com/Akulaepta13/Krusofiya-ScreenPick
AppSupportURL=https://github.com/Akulaepta13/Krusofiya-ScreenPick/issues
AppUpdatesURL=https://github.com/Akulaepta13/Krusofiya-ScreenPick/releases
AppMutex=Local\Krusofiya.ScreenPick.Running
VersionInfoVersion=1.1.10.0
DefaultDirName={localappdata}\Programs\Krusofiya\ScreenPick
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
MinVersion=10.0.17763
OutputDir=out
OutputBaseFilename=Krusofiya-ScreenPick-1.1.10-x64-Setup
SetupIconFile=src\Dove.ico
UninstallDisplayIcon={app}\ScreenPick.exe
WizardStyle=modern dynamic
WizardSizePercent=100,100
DisableWelcomePage=yes
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=no
DisableFinishedPage=yes
ShowLanguageDialog=no
CloseApplications=no
RestartApplications=no
ChangesAssociations=yes
Compression=lzma2/max
SolidCompression=yes
ArchiveExtraction=full

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"

[Messages]
ru.SetupAppRunningError=ScreenPick уже запущен.%n%nСохраните изменения и остановите запись. В меню «Пуск» откройте «Настройки ScreenPick» и нажмите Ctrl+Q. В старых версиях выберите «Выйти из ScreenPick».%n%nПосле выхода нажмите «ОК».
en.SetupAppRunningError=ScreenPick is running.%n%nSave your work and stop recording. Open ScreenPick Settings from Start and press Ctrl+Q. In older versions, select «Выйти из ScreenPick».%n%nClick OK after ScreenPick closes.
ru.UninstallAppRunningError=Перед удалением закройте ScreenPick.%n%nСохраните изменения и остановите запись. В меню «Пуск» откройте «Настройки ScreenPick» и нажмите Ctrl+Q.
en.UninstallAppRunningError=Close ScreenPick before uninstalling.%n%nSave your work and stop recording. Open ScreenPick Settings from Start and press Ctrl+Q.

[CustomMessages]
ru.UpgradeAction=Обновить
en.UpgradeAction=Update
ru.UpgradeTitle=Обновление ScreenPick
en.UpgradeTitle=Update ScreenPick
ru.UpgradeInfo=Ваши настройки и сочетания клавиш сохранятся.
en.UpgradeInfo=Your settings and keyboard shortcuts will stay the same.
ru.UseTitle=Снимки экрана и запись видео
en.UseTitle=Screenshots and screen recording
ru.UseInfo=При первом запуске можно выбрать ScreenPick вместо «Ножниц». Привычные сочетания клавиш сохранятся.
en.UseInfo=On first launch, you can assign Win + Shift + S and other Snipping Tool shortcuts to ScreenPick. The app is in Russian.
ru.GetVideo=Загрузка FFmpeg
en.GetVideo=Downloading FFmpeg
ru.GetVideoInfo=Файлы для записи видео с GitHub (119 МБ)
en.GetVideoInfo=Screen recording files from GitHub (119 MB)
ru.VideoChoice=Использовать FFmpeg для записи видео (119 МБ)
en.VideoChoice=Use FFmpeg for screen recording (119 MB)
ru.VideoOffline=Не удалось добавить FFmpeg. Продолжить установку ScreenPick без него?
en.VideoOffline=Couldn’t add FFmpeg. Continue installing ScreenPick without it?
ru.VideoWindows=Запись работает и без FFmpeg. При 60 кадрах в секунду он может снизить нагрузку на процессор.
en.VideoWindows=Windows records video by default. At 60 fps, FFmpeg may reduce CPU usage.
ru.VideoMissing=Для записи нужен FFmpeg или пакет мультимедиа Windows.
en.VideoMissing=Recording requires FFmpeg or the Windows Media Feature Pack.
ru.ClipDescription=Снимки экрана, выделение текста и запись видео
en.ClipDescription=Screen capture, text selection and screen recording
ru.Preferences=Настройки ScreenPick
en.Preferences=ScreenPick Settings

[Files]
Source: "out\SetupBanner.png"; Flags: dontcopy
Source: "{tmp}\ffmpeg-9.1.zip"; DestDir: "{app}\Video"; Excludes: "ffplay.exe,ffprobe.exe,doc\*,presets\*"; ExternalSize: 111000000; Flags: external extractarchive recursesubdirs ignoreversion; Check: IncludeVideo
Source: "bin\ScreenPick.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "bin\Microsoft.Web.WebView2.Core.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "bin\Microsoft.Web.WebView2.Wpf.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "bin\WebView2Loader.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "bin\zxing.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "bin\onnxruntime.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "bin\onnxruntime_providers_shared.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "bin\Microsoft.ML.OnnxRuntime.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "bin\System.Memory.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "bin\System.Buffers.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "bin\System.Numerics.Vectors.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "bin\System.Runtime.CompilerServices.Unsafe.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "bin\OCR\*"; DestDir: "{app}\OCR"; Flags: ignoreversion
Source: "bin\LICENSE"; DestDir: "{app}"
Source: "bin\LICENSE.txt"; DestDir: "{app}"
Source: "bin\NOTICE.txt"; DestDir: "{app}"
Source: "bin\ZXing-LICENSE.txt"; DestDir: "{app}"
Source: "bin\BRAND.md"; DestDir: "{app}"
Source: "bin\GUIDE.ru.md"; DestDir: "{app}"

Source: "bin\PLAN.md"; DestDir: "{app}"
Source: "bin\docs\*.md"; DestDir: "{app}\docs"
Source: "bin\docs\benchmark.csv"; DestDir: "{app}\docs"
Source: "bin\docs\ZXing-LICENSE.txt"; DestDir: "{app}\docs"

[Registry]
Root: HKCU; Subkey: "Software\Classes\Krusofiya.ScreenPick.Clip"; ValueType: string; ValueData: "Krusofiya ScreenPick"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Krusofiya.ScreenPick.Clip"; ValueType: string; ValueName: "URL Protocol"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\Krusofiya.ScreenPick.Clip\DefaultIcon"; ValueType: string; ValueData: """{app}\ScreenPick.exe"",0"
Root: HKCU; Subkey: "Software\Classes\Krusofiya.ScreenPick.Clip\shell\open\command"; ValueType: string; ValueData: """{app}\ScreenPick.exe"" --screenclip ""%1"""
Root: HKCU; Subkey: "Software\Krusofiya\ScreenPick\Capabilities"; ValueType: string; ValueName: "ApplicationName"; ValueData: "Krusofiya ScreenPick"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Krusofiya\ScreenPick\Capabilities"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "{cm:ClipDescription}"
Root: HKCU; Subkey: "Software\Krusofiya\ScreenPick\Capabilities"; ValueType: string; ValueName: "ApplicationIcon"; ValueData: """{app}\ScreenPick.exe"",0"
Root: HKCU; Subkey: "Software\Krusofiya\ScreenPick\Capabilities\URLAssociations"; ValueType: string; ValueName: "ms-screenclip"; ValueData: "Krusofiya.ScreenPick.Clip"
Root: HKCU; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "Krusofiya ScreenPick"; ValueData: "Software\Krusofiya\ScreenPick\Capabilities"; Flags: uninsdeletevalue

[Icons]
Name: "{userprograms}\Krusofiya ScreenPick"; Filename: "{app}\ScreenPick.exe"
Name: "{userprograms}\{cm:Preferences}"; Filename: "{app}\ScreenPick.exe"; Parameters: "--settings"

[Run]
Filename: "{app}\ScreenPick.exe"; Parameters: "--install"; Flags: nowait skipifsilent

[Code]
var
  ResumePath: String;
  UpdateSucceeded: Boolean;
  VideoOption: TNewCheckBox;
  VideoPage: TDownloadWizardPage;
  VideoReady, Upgrade: Boolean;

function HasEncoder(): Boolean;
var
  Root: String;
  Item: TFindRec;
begin
  Result := FileExists(ExpandConstant('{pf64}\FFmpeg\bin\ffmpeg.exe'));
  if Result then Exit;
  Root := ExpandConstant('{localappdata}\Microsoft\WinGet\Packages\Gyan.FFmpeg_Microsoft.Winget.Source_8wekyb3d8bbwe\');
  if FindFirst(Root + 'ffmpeg-*', Item) then
  try
    repeat
      Result := FileExists(Root + Item.Name + '\bin\ffmpeg.exe');
      if Result then Exit;
    until not FindNext(Item);
  finally
    FindClose(Item);
  end;
end;

procedure InitializeWizard();
var
  Hero: TBitmapImage;
  Title, Info, Hint: TNewStaticText;
  Extra: Boolean;
  Pad, W, H: Integer;
begin
  if WizardSilent then Exit;
  Upgrade := RegKeyExists(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\Krusofiya.ScreenPick_is1');
  Extra := not Upgrade and not HasEncoder();
  WizardForm.ReadyMemo.Visible := False;
  WizardForm.ReadyLabel.Visible := False;
  WizardForm.WizardSmallBitmapImage.Visible := False;
  Pad := ScaleX(26);
  W := WizardForm.OuterNotebook.Width;
  H := W * 296 div 1120;
  ExtractTemporaryFile('SetupBanner.png');
  Hero := TBitmapImage.Create(WizardForm);
  Hero.PngImage.LoadFromFile(ExpandConstant('{tmp}\SetupBanner.png'));
  Hero.Stretch := True;
  Hero.SetBounds(0,0,W,H);
  Hero.Parent := WizardForm.InnerPage;

  Title := TNewStaticText.Create(WizardForm);
  Title.Parent := WizardForm.ReadyPage;
  Title.Font.Size := 13;
  Title.Font.Style := [fsBold];
  if Upgrade then Title.Caption := CustomMessage('UpgradeTitle') else Title.Caption := CustomMessage('UseTitle');
  Title.Left := 0;
  Title.Top := 0;
  Info := TNewStaticText.Create(WizardForm);
  Info.Parent := WizardForm.ReadyPage;
  Info.AutoSize := False;
  Info.WordWrap := True;
  Info.SetBounds(0,Title.Top + Title.Height + ScaleY(6),W - 2*Pad,ScaleY(42));
  if Upgrade then Info.Caption := CustomMessage('UpgradeInfo') else Info.Caption := CustomMessage('UseInfo');
  Info.AdjustHeight;
  H := Info.Top + Info.Height;
  if Extra then begin
    VideoOption := TNewCheckBox.Create(WizardForm);
    VideoOption.Parent := WizardForm.ReadyPage;
    VideoOption.SetBounds(0,H + ScaleY(16),W - 2*Pad,ScaleY(22));
    VideoOption.Caption := CustomMessage('VideoChoice');
    VideoOption.Font.Style := [fsBold];
    Hint := TNewStaticText.Create(WizardForm);
    Hint.Parent := WizardForm.ReadyPage;
    Hint.AutoSize := False;
    Hint.WordWrap := True;
    Hint.SetBounds(ScaleX(18),VideoOption.Top+VideoOption.Height+ScaleY(1),W-2*Pad-ScaleX(18),ScaleY(44));
    if FileExists(ExpandConstant('{sysnative}\mfplat.dll')) and FileExists(ExpandConstant('{sysnative}\mfreadwrite.dll')) then
      Hint.Caption := CustomMessage('VideoWindows')
    else
      Hint.Caption := CustomMessage('VideoMissing');
    Hint.AdjustHeight;
    H := Hint.Top + Hint.Height;
    VideoPage := CreateDownloadPage(CustomMessage('GetVideo'), CustomMessage('GetVideoInfo'), nil);
    VideoPage.ShowBaseNameInsteadOfUrl := True;
  end;
  WizardForm.ClientHeight := WizardForm.ClientHeight - WizardForm.OuterNotebook.Height + Hero.Height + H + ScaleY(40);
  WizardForm.MainPanel.Visible := False;
  WizardForm.Bevel1.Visible := False;
  WizardForm.InnerNotebook.SetBounds(Pad,Hero.Height + ScaleY(17),W - 2*Pad,H + ScaleY(23));
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if WizardSilent then Exit;
  if (CurPageID = wpReady) and Upgrade then WizardForm.NextButton.Caption := CustomMessage('UpgradeAction');
end;

function IncludeVideo(): Boolean;
begin
  Result := VideoReady;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if (CurPageID <> wpReady) or (VideoOption = nil) then Exit;
  VideoReady := False;
  if not VideoOption.Checked then Exit;
  VideoPage.Clear;
  VideoPage.Add('https://github.com/GyanD/codexffmpeg/releases/download/9.1/ffmpeg-9.1-essentials_build.zip',
    'ffmpeg-9.1.zip', 'b9bbbb3acece000cbeec994f856649354e52c773807841e78908374b24d658fd');
  VideoPage.Show;
  try
    try
      VideoPage.Download;
      VideoReady := True;
    except
      Log(GetExceptionMessage);
      Result := False;
      if not VideoPage.AbortedByUser then
        Result := MsgBox(CustomMessage('VideoOffline'), mbConfirmation, MB_YESNO) = IDYES;
    end;
  finally
    VideoPage.Hide;
  end;
end;

function InitializeSetup(): Boolean;
var
  Key, Folder: String;
  I: Integer;
begin
  Key := ExpandConstant('{param:SCREENPICKUPDATE|}');
  Result := Key = '';
  if Result then Exit;
  if (Length(Key) <> 32) or not WizardSilent then Exit;
  for I := 1 to Length(Key) do
    if Pos(Copy(Key, I, 1), '0123456789abcdef') = 0 then Exit;
  if not RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\Krusofiya.ScreenPick_is1', 'InstallLocation', Folder) then Exit;
  if not FileExists(AddBackslash(Folder) + 'ScreenPick.exe') then Exit;
  if not CheckForMutexes('Local\Krusofiya.ScreenPick.Running') then Exit;
  CreateMutex('Local\Krusofiya.ScreenPick.Ready.' + Key);
  for I := 1 to 300 do begin
    if not CheckForMutexes('Local\Krusofiya.ScreenPick.Running') then begin
      ResumePath := AddBackslash(Folder) + 'ScreenPick.exe';
      Result := True;
      Exit;
    end;
    Sleep(50);
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssDone then UpdateSucceeded := True;
end;

procedure DeinitializeSetup();
var
  Code: Integer;
  Args: String;
begin
  if (ResumePath = '') or not FileExists(ResumePath) then Exit;
  Args := '--background';
  if UpdateSucceeded then Args := '--updated={#SetupSetting("AppVersion")}';
  if not Exec(ResumePath, Args, ExtractFileDir(ResumePath), SW_HIDE, ewNoWait, Code) then
    Log('Could not restart ScreenPick. Error ' + IntToStr(Code));
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Value: string;
begin
  if CurUninstallStep <> usUninstall then Exit;
  if RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'ScreenPick', Value) and
     (CompareText(Value, '"' + ExpandConstant('{app}\ScreenPick.exe') + '" --background') = 0) then
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'ScreenPick');
end;
