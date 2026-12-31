[Setup]
AppId=Krusofiya.ScreenPick
AppName=Krusofiya ScreenPick
AppVersion=1.2.5
AppPublisher=Krusofiya
AppPublisherURL=https://github.com/Akulaepta13/Krusofiya-ScreenPick
AppSupportURL=https://github.com/Akulaepta13/Krusofiya-ScreenPick/issues
AppUpdatesURL=https://github.com/Akulaepta13/Krusofiya-ScreenPick/releases
VersionInfoVersion=1.2.5.0
DefaultDirName={localappdata}\Programs\Krusofiya\ScreenPick
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
MinVersion=10.0.17763
OutputDir=out
OutputBaseFilename=Krusofiya-ScreenPick-1.2.5-x64-Setup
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
LanguageDetectionMethod=uilanguage
UsePreviousLanguage=no
CloseApplications=no
RestartApplications=no
ChangesAssociations=yes
Compression=lzma2/max
SolidCompression=yes
ArchiveExtraction=full

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"

[CustomMessages]
ru.AutoClose=ScreenPick перезапустится после обновления. Настройки и сочетания клавиш сохранятся.
en.AutoClose=ScreenPick will restart after the update. Your settings and shortcuts will be preserved.
ru.LegacyTitle=Закройте ScreenPick для продолжения
en.LegacyTitle=Close ScreenPick to continue
ru.LegacyClose=В настройках выберите «Выйти из ScreenPick» и подтвердите выход. Установка продолжится автоматически.
en.LegacyClose=In Settings, select “Выйти из ScreenPick” (Quit ScreenPick) and confirm. Setup will continue automatically.
ru.LegacyUpdate=В настройках выберите «Выйти из ScreenPick» и подтвердите выход. Обновление начнётся автоматически.
en.LegacyUpdate=In Settings, select “Выйти из ScreenPick” (Quit ScreenPick) and confirm. The update will start automatically.
ru.OpenSettings=Открыть настройки
en.OpenSettings=Open settings
ru.ShowSettings=Показать настройки
en.ShowSettings=Show settings
ru.WaitTitle=Подтвердите выход из ScreenPick
en.WaitTitle=Waiting for ScreenPick to close
ru.WaitInfo=Внизу слева выберите «Выйти из ScreenPick». После подтверждения установка продолжится автоматически.
en.WaitInfo=Select Quit ScreenPick at the bottom left (“Выйти из ScreenPick” in older versions) and confirm. Setup will continue automatically.
ru.Closing=Закрываем ScreenPick…
en.Closing=Closing ScreenPick…
ru.Continuing=Продолжить
en.Continuing=Continue
ru.BusyTitle=ScreenPick ещё работает
en.BusyTitle=ScreenPick is still running
ru.SetupBusy=Завершите захват или запись, закройте редактор и дождитесь сохранения снимков и окончания загрузок.
en.SetupBusy=Finish capturing or recording, close the editor and wait for saves and downloads to finish.
ru.RetryClose=Повторить
en.RetryClose=Retry
ru.ManualExit=В меню «Пуск» откройте «Настройки ScreenPick». Выберите «Выйти из ScreenPick» и подтвердите выход.
en.ManualExit=Open ScreenPick Settings from Start. Select Quit ScreenPick (“Выйти из ScreenPick” in older versions) and confirm.
ru.UninstallExit=В открывшихся настройках нажмите «Выйти из ScreenPick». Затем вернитесь сюда и нажмите «Повторить».
en.UninstallExit=Select Quit ScreenPick in Settings, then return here and click Retry.
ru.UpgradeAction=Обновить
en.UpgradeAction=Update
ru.UpgradeTitle=Обновление до версии {#SetupSetting("AppVersion")}
en.UpgradeTitle=Update to version {#SetupSetting("AppVersion")}
ru.UpgradeInfo=Ваши настройки и сочетания клавиш сохранятся.
en.UpgradeInfo=Your settings and keyboard shortcuts will stay the same.
ru.UseTitle=Снимки экрана и запись видео
en.UseTitle=Screenshots and screen recording
ru.UseInfo=При первом запуске можно включить захват по Win + Shift + S и автозапуск ScreenPick при входе в Windows.
en.UseInfo=On first launch, you can enable Win + Shift + S and start ScreenPick with Windows.
ru.GetVideo=Загрузка FFmpeg
en.GetVideo=Downloading FFmpeg
ru.GetVideoInfo=Файлы для записи видео с GitHub (119 МБ)
en.GetVideoInfo=Screen recording files from GitHub (119 MB)
ru.VideoChoice=Добавить FFmpeg для записи видео (119 МБ)
en.VideoChoice=Add FFmpeg for screen recording (119 MB)
ru.VideoOffline=Не удалось добавить FFmpeg. Продолжить установку ScreenPick без него?
en.VideoOffline=Couldn’t add FFmpeg. Continue installing ScreenPick without it?
ru.VideoWindows=По умолчанию видео записывает Windows. При 60 кадрах в секунду FFmpeg может снизить нагрузку на процессор.
en.VideoWindows=Windows handles recording by default. At 60 fps, FFmpeg may reduce CPU usage.
ru.VideoMissing=Для записи нужен FFmpeg или пакет мультимедиа Windows.
en.VideoMissing=Recording requires FFmpeg or the Windows Media Feature Pack.
ru.ClipDescription=Снимки экрана, выделение текста и запись видео
en.ClipDescription=Screen capture, text selection and screen recording
ru.Preferences=Настройки ScreenPick
en.Preferences=ScreenPick Settings

[Files]
Source: "out\SetupBanner.png"; Flags: dontcopy
Source: "{tmp}\ffmpeg-9.1.zip"; DestDir: "{app}\Video"; Excludes: "ffplay.exe,ffprobe.exe,doc\*,presets\*"; ExternalSize: 111000000; Flags: external extractarchive recursesubdirs ignoreversion; Check: IncludeVideo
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
Source: "bin\Tabler-LICENSE.txt"; DestDir: "{app}"
Source: "bin\BRAND.md"; DestDir: "{app}"
Source: "bin\GUIDE.ru.md"; DestDir: "{app}"

Source: "bin\PLAN.md"; DestDir: "{app}"
Source: "bin\docs\*.md"; DestDir: "{app}\docs"
Source: "bin\docs\benchmark.csv"; DestDir: "{app}\docs"
Source: "bin\docs\ZXing-LICENSE.txt"; DestDir: "{app}\docs"
; Keep the old executable if Windows prevents replacing a dependency during an upgrade.
Source: "bin\ScreenPick.exe"; DestDir: "{app}"; Flags: ignoreversion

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
Filename: "{app}\ScreenPick.exe"; Parameters: "{code:StartArgs}"; Flags: nowait skipifsilent

[Code]
const
  SW_RESTORE = 9;
var
  ResumePath: String;
  UpdateSucceeded: Boolean;
  VideoOption: TNewCheckBox;
  VideoPage: TDownloadWizardPage;
  VideoReady, Upgrade: Boolean;
  Title, Info: TNewStaticText;
  ExitTimer: Longword;
  CloseTicks, FocusTicks: Integer;

function StartArgs(Param: String): String;
begin
  if Upgrade then Result := '--updated={#SetupSetting("AppVersion")}' else Result := '--install';
end;

function OpenEvent(Access: Longword; Inherit: Boolean; Name: String): Longword;
external 'OpenEventW@kernel32.dll stdcall';
function SignalEvent(Event: Longword): Boolean;
external 'SetEvent@kernel32.dll stdcall';
function CloseKernelHandle(Handle: Longword): Boolean;
external 'CloseHandle@kernel32.dll stdcall';
function Foreground(): Longword;
external 'GetForegroundWindow@user32.dll stdcall setuponly';
function BringForward(Window: Longword): Boolean;
external 'SetForegroundWindow@user32.dll stdcall setuponly';
function VisibleWindow(Window: Longword): Boolean;
external 'IsWindowVisible@user32.dll stdcall setuponly';
function Minimized(Window: Longword): Boolean;
external 'IsIconic@user32.dll stdcall setuponly';
function RestoreAsync(Window: Longword; Command: Integer): Boolean;
external 'ShowWindowAsync@user32.dll stdcall setuponly';
function ActivePopup(Window: Longword): Longword;
external 'GetLastActivePopup@user32.dll stdcall setuponly';
function WindowThread(Window: Longword; var PID: Longword): Longword;
external 'GetWindowThreadProcessId@user32.dll stdcall setuponly';
function OpenApp(Access: Longword; Inherit: Boolean; PID: Longword): Longword;
external 'OpenProcess@kernel32.dll stdcall setuponly';
function AppPath(Handle, Flags: Longword; Path: String; var Size: Longword): Boolean;
external 'QueryFullProcessImageNameW@kernel32.dll stdcall setuponly';
function SetTimer(Window, ID, Interval, Callback: Longword): Longword;
external 'SetTimer@user32.dll stdcall setuponly';
function KillTimer(Window, ID: Longword): Boolean;
external 'KillTimer@user32.dll stdcall setuponly';

function Running(): Boolean;
begin
  Result := CheckForMutexes('Local\Krusofiya.ScreenPick.Running');
end;

function ContactScreenPick(Suffix: String; Send: Boolean): Boolean;
var
  Handle: Longword;
begin
  Handle := OpenEvent(2, False, 'Local\Krusofiya.ScreenPick.Settings' + Suffix);
  Result := Handle <> 0;
  if not Result then Exit;
  try
    if Send then Result := SignalEvent(Handle);
  finally
    CloseKernelHandle(Handle);
  end;
end;

function SettingsWindow(): Longword;
var
  Window, PID, Process, Size: Longword;
  Path: String;
begin
  Result := 0;
  Window := FindWindowByWindowName('Настройки ScreenPick');
  if Window = 0 then Window := FindWindowByWindowName('ScreenPick settings');
  if (Window = 0) or not VisibleWindow(Window) then Exit;
  if WindowThread(Window, PID) = 0 then Exit;
  Process := OpenApp($1000, False, PID);
  if Process = 0 then Exit;
  try
    Size := 1024;
    SetLength(Path, Size);
    if AppPath(Process, 0, Path, Size) and
       (CompareText(ExtractFileName(Copy(Path, 1, Size)), 'ScreenPick.exe') = 0) then Result := Window;
  finally
    CloseKernelHandle(Process);
  end;
end;

// Legacy settings can open behind Setup. Stop requesting focus as soon as the user switches away.
procedure FocusSettings();
var
  Window, Popup, Current: Longword;
begin
  if FocusTicks = 0 then Exit;
  Dec(FocusTicks);
  Current := Foreground();
  if Current = 0 then Exit;
  if Current <> WizardForm.Handle then begin FocusTicks := 0; Exit; end;
  Window := SettingsWindow();
  if Window = 0 then Exit;
  if Minimized(Window) then begin RestoreAsync(Window, SW_RESTORE); Exit; end;
  Popup := ActivePopup(Window);
  if VisibleWindow(Popup) then Window := Popup;
  // Activation across input queues can finish after the call returns.
  if Foreground() = WizardForm.Handle then BringForward(Window);
end;

procedure ReadyText(Heading, Body, Action: String);
begin
  Title.Caption := CustomMessage(Heading);
  Info.Caption := CustomMessage(Body);
  if Action <> '' then WizardForm.NextButton.Caption := CustomMessage(Action);
end;

procedure StopWaiting();
begin
  if ExitTimer <> 0 then KillTimer(0, ExitTimer);
  ExitTimer := 0;
end;

procedure CheckExit(Window, Msg, ID, Tick: Longword);
begin
  if (ExitTimer = 0) or (ID <> ExitTimer) then Exit;
  if (WizardForm.CurPageID <> wpReady) or not WizardForm.Enabled then Exit;
  if Running() then begin
    FocusSettings();
    if CloseTicks > 0 then begin
      Dec(CloseTicks);
      if CloseTicks = 0 then begin
        ReadyText('BusyTitle', 'SetupBusy', 'RetryClose');
        WizardForm.NextButton.Enabled := True;
      end;
    end;
    Exit;
  end;
  StopWaiting();
  WizardForm.NextButton.Enabled := True;
  PostMessage(WizardForm.NextButton.Handle, $00F5, 0, 0);
end;

function WaitForScreenPick(): Boolean;
begin
  Result := Running();
  if not Result then Exit;
  CloseTicks := 0;
  FocusTicks := 0;
  if ExitTimer = 0 then ExitTimer := SetTimer(0, 0, 200, CreateCallback(@CheckExit));
  if ContactScreenPick('.Setup', True) then begin
    CloseTicks := 6;
    ReadyText('Closing', 'UpgradeInfo', 'Continuing');
    WizardForm.NextButton.Enabled := ExitTimer = 0;
  end else if ContactScreenPick('', True) then begin
    ReadyText('WaitTitle', 'WaitInfo', 'ShowSettings');
    FocusTicks := 30;
    FocusSettings();
  end else begin
    ReadyText('LegacyTitle', 'ManualExit', 'RetryClose');
  end;
end;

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

procedure MeasureInfo(Key: String; var Height: Integer);
begin
  Info.Caption := CustomMessage(Key);
  Info.AdjustHeight;
  if Info.Height > Height then Height := Info.Height;
end;

procedure InitializeWizard();
var
  Hero: TBitmapImage;
  Hint: TNewStaticText;
  Extra: Boolean;
  Pad, W, H, ButtonWidth: Integer;
begin
  if WizardSilent then Exit;
  Upgrade := RegKeyExists(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\Krusofiya.ScreenPick_is1');
  Extra := not Upgrade and not HasEncoder();
  WizardForm.ReadyMemo.Visible := False;
  WizardForm.ReadyLabel.Visible := False;
  WizardForm.WizardSmallBitmapImage.Visible := False;
  Pad := ScaleX(24);
  W := WizardForm.OuterNotebook.Width;
  ExtractTemporaryFile('SetupBanner.png');
  Hero := TBitmapImage.Create(WizardForm);
  Hero.PngImage.LoadFromFile(ExpandConstant('{tmp}\SetupBanner.png'));
  Hero.Stretch := True;
  Hero.SetBounds(0,0,W,W * Hero.PngImage.Height div Hero.PngImage.Width);
  Hero.Parent := WizardForm.InnerPage;

  Title := TNewStaticText.Create(WizardForm);
  Title.Parent := WizardForm.ReadyPage;
  Title.Font.Name := 'Segoe UI Semibold';
  Title.Font.Size := 14;
  Title.Caption := CustomMessage('UpgradeTitle');
  Title.Left := 0;
  Title.Top := 0;
  Info := TNewStaticText.Create(WizardForm);
  Info.Parent := WizardForm.ReadyPage;
  Info.AutoSize := False;
  Info.WordWrap := True;
  Info.Font.Size := 10;
  Info.SetBounds(0,Title.Height + ScaleY(6),W - 2*Pad,ScaleY(40));
  H := 0;
  MeasureInfo('UseInfo', H);
  MeasureInfo('AutoClose', H);
  MeasureInfo('LegacyClose', H);
  MeasureInfo('LegacyUpdate', H);
  MeasureInfo('WaitInfo', H);
  MeasureInfo('SetupBusy', H);
  MeasureInfo('ManualExit', H);
  Info.Height := H;
  H := Info.Top + H;
  ButtonWidth := WizardForm.CalculateButtonWidth([CustomMessage('OpenSettings'), CustomMessage('ShowSettings')]);
  if ButtonWidth > WizardForm.NextButton.Width then begin
    WizardForm.NextButton.Left := WizardForm.NextButton.Left + WizardForm.NextButton.Width - ButtonWidth;
    WizardForm.NextButton.Width := ButtonWidth;
  end;
  if Extra then begin
    VideoOption := TNewCheckBox.Create(WizardForm);
    VideoOption.Parent := WizardForm.ReadyPage;
    VideoOption.SetBounds(0,H + ScaleY(16),W - 2*Pad,ScaleY(22));
    VideoOption.Caption := CustomMessage('VideoChoice');
    VideoOption.Font.Name := 'Segoe UI Semibold';
    VideoOption.Font.Size := 10;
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
  if CurPageID <> wpReady then begin StopWaiting(); Exit; end;
  if Running() and not ContactScreenPick('.Setup', False) then begin
    if not ContactScreenPick('', False) then ReadyText('LegacyTitle', 'ManualExit', 'Continuing')
    else if Upgrade then ReadyText('UpgradeTitle', 'LegacyUpdate', 'OpenSettings')
    else ReadyText('LegacyTitle', 'LegacyClose', 'OpenSettings');
  end else if Upgrade then begin
    if Running() then ReadyText('UpgradeTitle', 'AutoClose', 'UpgradeAction')
    else ReadyText('UpgradeTitle', 'UpgradeInfo', 'UpgradeAction');
  end else ReadyText('UseTitle', 'UseInfo', '');
end;

function IncludeVideo(): Boolean;
begin
  Result := VideoReady;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if (CurPageID <> wpReady) or WizardSilent then Exit;
  if WaitForScreenPick() then begin Result := False; Exit; end;
  StopWaiting();
  if VideoOption = nil then Exit;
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

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if Running() then Result := CustomMessage('SetupBusy');
end;

function InitializeUninstall(): Boolean;
var
  Prompt: String;
begin
  Result := not Running();
  if Result or UninstallSilent then Exit;
  while Running() do begin
    if ContactScreenPick('', True) then Prompt := CustomMessage('UninstallExit')
    else Prompt := CustomMessage('ManualExit');
    if MsgBox(Prompt, mbInformation, MB_RETRYCANCEL) <> IDRETRY then Exit;
  end;
  Result := True;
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
  if not Running() then Exit;
  CreateMutex('Local\Krusofiya.ScreenPick.Ready.' + Key);
  for I := 1 to 300 do begin
    if not Running() then begin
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
  StopWaiting();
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
