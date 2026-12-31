param([switch]$LocalTranslation,[switch]$PrintTest,[switch]$Test,[switch]$Lab,[switch]$PartsOnly,[switch]$Next,[switch]$Alpha3,[switch]$Alpha4,[switch]$Alpha5,[switch]$Alpha6,[switch]$Alpha7)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$null=[xml][IO.File]::ReadAllText("$PSScriptRoot\src\Guide.xaml")
$bin=if($Alpha7){'bin-alpha7'}elseif($Alpha6){'bin-alpha6'}elseif($Alpha5){'bin-alpha5'}elseif($Alpha4){'bin-alpha4'}elseif($Alpha3){'bin-alpha3'}elseif($Next){'bin-next'}else{'bin'}
if($LocalTranslation){$bin='bin-local'}
Add-Type -AssemblyName System.IO.Compression.FileSystem
New-Item -Path $bin,"$bin\OCR",packages -ItemType Directory -Force | Out-Null
function Restore-VerifiedFile($path,$uri,$hash){
    if(!(Test-Path -LiteralPath $path)){
        # Avoid per-chunk Windows PowerShell progress updates on the CI runner.
        if($env:GITHUB_ACTIONS -eq 'true'){$ProgressPreference='SilentlyContinue'}
        $staged="$path.download-$PID"
        try{
            Invoke-WebRequest -UseBasicParsing -Uri $uri -OutFile $staged
            if((Get-FileHash -LiteralPath $staged -Algorithm SHA256).Hash -ne $hash){throw "Invalid file hash $path"}
            Move-Item -LiteralPath $staged -Destination $path
        }finally{
            if(Test-Path -LiteralPath $staged){Remove-Item -LiteralPath $staged -Force}
        }
    }elseif((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $hash){
        throw "Invalid file hash $path"
    }
}
function Restore-PackageFile($name,$version,$hash,$entries,$names=@{},$folder=$bin){
    $file="$name.$version.nupkg"
    $archive="packages\$file"
    Restore-VerifiedFile $archive "https://api.nuget.org/v3-flatcontainer/$name/$version/$file" $hash
    $zip=[IO.Compression.ZipFile]::OpenRead((Resolve-Path $archive).Path)
    try{
        foreach($entry in $entries){
            $file=$zip.GetEntry($entry)
            if(!$file){throw "Missing $entry"}
            $destination=$file.Name
            if($names.ContainsKey($entry)){$destination=$names[$entry]}
            $out=Join-Path "$PSScriptRoot\$folder" $destination
            [IO.Compression.ZipFileExtensions]::ExtractToFile($file,$out,$true)
        }
    } finally {$zip.Dispose()}
}
Restore-PackageFile microsoft.web.webview2 1.0.4402.50 CE932A5FC2E49A050839434EEC3D31F8FF0B7CB8E2FFCC79CB541B256F4B1F2B @('lib/net462/Microsoft.Web.WebView2.Core.dll','lib/net462/Microsoft.Web.WebView2.Wpf.dll','runtimes/win-x64/native/WebView2Loader.dll','LICENSE.txt','NOTICE.txt')
Restore-PackageFile zxing.net 0.16.11 7D39234D668E558B3D374D18116ED57021D7C0DF482801F1E1DB4F1DB9314EC3 @('lib/net48/zxing.dll')
Restore-PackageFile microsoft.ml.onnxruntime 1.31.1 6871CCBC97F3D5BDB4095A1DCEC33AA78D56F6ED8DE5980EF5FA1D9F2E7C679A @(
    'runtimes/win-x64/native/onnxruntime.dll','runtimes/win-x64/native/onnxruntime_providers_shared.dll','LICENSE','ThirdPartyNotices.txt'
) @{'LICENSE'='OCR\ONNX-LICENSE.txt';'ThirdPartyNotices.txt'='OCR\ONNX-ThirdPartyNotices.txt'}
Restore-PackageFile microsoft.ml.onnxruntime.managed 1.31.1 134E3DF3108C106AC64749B820129D6C7943BF81BA91149A5278FEBDFEBF4F6F @('lib/netstandard2.0/Microsoft.ML.OnnxRuntime.dll')
Restore-PackageFile system.memory 4.5.5 10F43DA352A29FB2B3188E4EDD4DCF5100194C8B526E4F61FE2E2B5623775A22 @(
    'lib/net461/System.Memory.dll','LICENSE.TXT','THIRD-PARTY-NOTICES.TXT'
) @{'LICENSE.TXT'='OCR\MicrosoftLibs-LICENSE.txt';'THIRD-PARTY-NOTICES.TXT'='OCR\MicrosoftLibs-ThirdPartyNotices.txt'}
Restore-PackageFile system.buffers 4.5.1 C30B3DD2C7E2F4CEE4B823D692FD42118309B42AB1F5007F923D329A5B0D6B12 @('lib/net461/System.Buffers.dll')
Restore-PackageFile system.runtime.compilerservices.unsafe 4.5.3 96764C52A44EE1161151E48EF07489F72047A851CB55B99E9F01D6908536D1A9 @('lib/net461/System.Runtime.CompilerServices.Unsafe.dll')
Restore-PackageFile system.numerics.vectors 4.5.0 A9D49320581FDA1B4F4BE6212C68C01A22CDF228026099C20A8EABEFCF90F9CF @('lib/net46/System.Numerics.Vectors.dll')
$model='eslav_PP-OCRv5_mobile_rec'
$modelSource="https://huggingface.co/PaddlePaddle/${model}_onnx/resolve/9a32171fc5718746875e1a261818884517975013"
Restore-VerifiedFile "packages\$model.onnx" "$modelSource/inference.onnx" B3018EF2B09A0250B6E0C8E871C927098363E5FD4DF890CC68E8358EB0AAF1BD
Restore-VerifiedFile "packages\$model.yml" "$modelSource/inference.yml" 025039BAC23EB4A308EFCEFA4D58EAB3AF440767815C6BA6938468BF6353EE5A
Copy-Item -LiteralPath "packages\$model.onnx","packages\$model.yml",'docs\PaddleOCR-LICENSE.txt','docs\PaddleOCR-NOTICE.txt' -Destination "$bin\OCR" -Force
$pageModels=@()
foreach($scriptModel in @(
    @('arabic_PP-OCRv5_mobile_rec','14aaedcd75825982689ecf5cd64ab33ee083215a','799113EBF267FBE742DEB99EB36E8D42C9DDC5291CEACF92ADD41B4D52A59110','21368419E6C016C31DB55D316D59E11C128E1913E6E6FE10287084710043D3A6'),
    @('devanagari_PP-OCRv5_mobile_rec','251aec19e36739540d35e2cc943f6aa7503b98e5','CB789212CE96C69D3E74728AE4309D179281D68CB3945D0616B67CAFAB41C986','9BD172DD26440C8CE94D1CDE5D5BAEA6AEFDC7CF3C5C8492E0BEEDEF656D4E54'),
    @('korean_PP-OCRv5_mobile_rec','5c6f574b8e2230adf4287b33e736d71b9fabd28e','92F0B7785E64FC9090106A241CF4C1EB97472824558272751B88A2A4476D3A08','F757FA1C40E99EDCF27E9CCE879B93EB2A51FA46F5EF39095689B8C37DD75998'),
    @('latin_PP-OCRv5_mobile_rec','89d3a50e2c27e2e7cceeab0e944c25c807d5db4f','7888113072263CB471B93F66DD5E2AD70548DC526FA1ACE760D0D973DD121498','0BBE984570F597AF3638E50BDF2E8276F3AB26A61966096538B3B0D1849F5C84')
)){
    $model=$scriptModel[0]
    $modelSource="https://huggingface.co/PaddlePaddle/${model}_onnx/resolve/$($scriptModel[1])"
    Restore-VerifiedFile "packages\$model.onnx" "$modelSource/inference.onnx" $scriptModel[2]
    Restore-VerifiedFile "packages\$model.yml" "$modelSource/inference.yml" $scriptModel[3]
    $pageModels+="packages\$model.onnx"
    Copy-Item -LiteralPath "packages\$model.yml" -Destination "$bin\OCR" -Force
}
$rec='PP-OCRv5_mobile_rec'
$det='PP-OCRv5_mobile_det'
$recSource="https://huggingface.co/PaddlePaddle/${rec}_onnx/resolve/ed152b8b495f84de93cda5709d768548a9127622"
$detSource="https://huggingface.co/PaddlePaddle/${det}_onnx/resolve/e6f4fa85f00e168c862bc462aebca69eef9b3d3d"
Restore-VerifiedFile "packages\$rec.onnx" "$recSource/inference.onnx" DA72DC72CA4DC220DF0DFDE68C1DEDC31C58D3E76A25871122E5056227D50092
Restore-VerifiedFile "packages\$rec.yml" "$recSource/inference.yml" 5DFEB2777F6D0DB8177D8128A8ACFCF6E6276DC4AC73EA3BF0DC06D6A5E85D8E
Restore-VerifiedFile "packages\$det.onnx" "$detSource/inference.onnx" A431985659DC921974177A95ADCFBB90FD9E51989A5E04D70D0B75F597B6E61D
Copy-Item -LiteralPath "packages\$rec.yml" -Destination "$bin\OCR" -Force
$pageModels+=@("packages\$rec.onnx","packages\$det.onnx")
# Build-only dependencies stay outside the application. Protobuf requires System.Memory 4.0.1.1.
$fold='out\ocr-build'
New-Item -ItemType Directory -Path $fold -Force | Out-Null
Restore-PackageFile onnxsharp 0.3.2 9AA9E3E9434A60CEA10CB537FB7EF46DA53257C02AA0194D3D2D679B8CFD053A @('lib/netstandard2.0/OnnxSharp.dll') -folder $fold
Restore-PackageFile google.protobuf 3.29.3 A686311602EF57716A22F9D104F76640D2C7B586AA4AA7BCF0D4A3727141C320 @('lib/net45/Google.Protobuf.dll') -folder $fold
Restore-PackageFile system.memory 4.5.3 0AF97B45B45B46EF6A2B37910568DABD492C793DA3859054595D523E2A545859 @('lib/netstandard2.0/System.Memory.dll') -folder $fold
Copy-Item -LiteralPath "$bin\System.Buffers.dll","$bin\System.Runtime.CompilerServices.Unsafe.dll","$bin\System.Numerics.Vectors.dll" -Destination $fold -Force
$fx="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
& "$fx\csc.exe" /nologo /optimize+ /platform:x64 /codepage:65001 "/r:$fx\netstandard.dll" "/r:$fold\Google.Protobuf.dll" "/r:$fold\OnnxSharp.dll" "/r:$fold\System.Memory.dll" "/out:$fold\FoldOcr.exe" tools\FoldOcr.cs
if($LASTEXITCODE){throw 'OCR optimizer compilation failed'}
& ".\$fold\FoldOcr.exe" "$bin\OCR" @pageModels
if($LASTEXITCODE){throw 'OCR model preparation failed'}
Copy-Item docs\ZXing-LICENSE.txt,docs\Tabler-LICENSE.txt,GUIDE.ru.md,PLAN.md,BRAND.md,LICENSE -Destination $bin -Force
New-Item -ItemType Directory -Path $bin\docs -Force | Out-Null
$repo='Akulaepta13/Krusofiya-ScreenPick'
$tag='v1.2.5'
foreach($page in 'README.md','README.ru.md'){
    $content=[IO.File]::ReadAllText("$PSScriptRoot\$page")
    $content=$content.Replace('(docs/media/', "(https://raw.githubusercontent.com/$repo/$tag/docs/media/")
    $content=$content.Replace('(docs/', "(https://github.com/$repo/blob/$tag/docs/")
    [IO.File]::WriteAllText("$PSScriptRoot\$bin\$page",$content)
}
Copy-Item docs\ZXing-LICENSE.txt,docs\MEASUREMENTS.md,docs\ALPHA4.md,docs\ALPHA5.md,docs\ALPHA6.md,docs\ALPHA7.md,docs\benchmark.csv -Destination $bin\docs -Force
$refs=@('/nologo','/optimize+','/platform:x64','/codepage:65001','/r:System.dll','/r:System.Core.dll','/r:System.Xaml.dll','/r:System.Runtime.Serialization.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll',"/r:$fx\WPF\WindowsBase.dll","/r:$fx\WPF\PresentationCore.dll","/r:$fx\WPF\PresentationFramework.dll","/r:$fx\WPF\UIAutomationClient.dll","/r:$fx\WPF\UIAutomationTypes.dll","/r:$bin\Microsoft.Web.WebView2.Core.dll","/r:$bin\Microsoft.Web.WebView2.Wpf.dll","/r:$bin\zxing.dll")
$refs+=@('System.Runtime','System.Runtime.WindowsRuntime','System.Runtime.InteropServices.WindowsRuntime') | ForEach-Object { "/r:$fx\$_.dll" }
$refs+=@("/r:$fx\netstandard.dll","/r:$bin\Microsoft.ML.OnnxRuntime.dll","/r:$bin\System.Memory.dll")
$refs+='/r:System.IO.Compression.dll'
$refs+=@('Foundation','Graphics','Media','UI','Globalization','Storage') | ForEach-Object { "/r:$env:WINDIR\System32\WinMetadata\Windows.$_.winmd" }
function Build-Target($name,$sources,$options) {
    if(!($sources -match '\\Ui\.cs$')){$sources=@($sources)+'src\Ui.cs'}
    $options=@($options)+'/resource:src\English.tsv,English.tsv'
    & "$fx\csc.exe" @refs @options "/out:$name.exe" @sources
    if($LASTEXITCODE){throw "Compile failed $name"}
}
$app=@('/target:winexe','/win32icon:src\Dove.ico','/resource:src\Dove.png,Dove.png','/resource:src\Happ.png,Happ.png','/resource:src\Motion.xaml,Motion.xaml','/resource:src\Preferences.xaml,Preferences.xaml','/resource:src\Guide.xaml,Guide.xaml','/resource:docs\media\practice.jpg,Practice.jpg')
New-Item -ItemType Directory -Path out -Force | Out-Null
Build-Target out\EntranceArt @('src\Tabler.cs','src\Palette.cs','src\SmoothBorder.cs','src\Selection.cs','tests\EntranceArt.cs') @('/target:exe')
& .\out\EntranceArt.exe out
if($LASTEXITCODE){throw 'Toolbar render failed'}
foreach($art in 'Dark.ru.bin','Light.ru.bin','Dark.en.bin','Light.en.bin'){$app+="/resource:out\$art,$art"}
foreach($scale in 4..8){
    foreach($art in "Lens$scale.bin","LensPlain$scale.bin"){$app+="/resource:out\$art,$art"}
}
$app+=@('/resource:src\TranslationAssets.tsv,TranslationAssets.tsv','/resource:src\translate.py,translate.py','/resource:docs\TRANSLATION.md,TRANSLATION.md')
$src=@(Get-ChildItem src\*.cs | ForEach-Object FullName)
$app+=@('/resource:src\GuideSunset.jpeg,GuideSunset.jpeg','/resource:src\GuideRange.jpeg,GuideRange.jpeg','/resource:src\GuideGlacier.jpeg,GuideGlacier.jpeg')
$ocr=@('src\Ocr.cs','src\OcrSelection.cs','src\OcrAgreement.cs','src\PaddleOcr.cs')
function Write-SetupBanner {
    Add-Type -AssemblyName PresentationFramework
    $layout=[Windows.Markup.XamlReader]::Parse([IO.File]::ReadAllText("$PSScriptRoot\src\SetupBanner.xaml"))
    $layout.FindName('Landscape').Source=[Windows.Media.Imaging.BitmapFrame]::Create([uri]"$PSScriptRoot\docs\media\practice.jpg")
    $layout.FindName('Brand').Source=[Windows.Media.Imaging.BitmapFrame]::Create([uri]"$PSScriptRoot\src\Dove.png")
    $size=[Windows.Size]::new($layout.Width,$layout.Height)
    $layout.Measure($size)
    $layout.Arrange([Windows.Rect]::new($size))
    $layout.UpdateLayout()
    $banner=[Windows.Media.Imaging.RenderTargetBitmap]::new($size.Width,$size.Height,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $banner.Render($layout)
    $png=[Windows.Media.Imaging.PngBitmapEncoder]::new()
    $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($banner))
    $null=New-Item -Type Directory -Path "$PSScriptRoot\out" -Force
    $output=[IO.File]::Create("$PSScriptRoot\out\SetupBanner.png")
    try{$png.Save($output)}finally{$output.Dispose()}
}
if(!$PartsOnly){
    if($LocalTranslation){
        . "$PSScriptRoot\translation-pack.ps1"
        Build-Target $bin\ScreenPick $src ($app+@('/define:LOCAL_TRANSLATION'))
    }else{Build-Target $bin\ScreenPick $src $app}
    Write-SetupBanner
}
if($PrintTest -or $Test -or $Lab){
    New-Item -Path out -ItemType Directory -Force | Out-Null
    Copy-Item $bin\*.dll -Destination out -Force
    Copy-Item -LiteralPath "$bin\OCR" -Destination out -Recurse -Force
    Build-Target out\EdgeTest @('src\EdgeLight.cs','src\LightHost.cs','tests\EdgeTest.cs') @('/main:EdgeTest')
}
if($PrintTest -or $Test){
    & ".\out\EdgeTest.exe"
    if($LASTEXITCODE){throw 'Test failed EdgeTest'}
    Build-Target out\PrintScreenTest ($src+'tests\PrintScreenTest.cs'+'tests\TextTest.cs') @('/main:PrintScreenTest')
    & ".\out\PrintScreenTest.exe"
    if($LASTEXITCODE){throw 'Test failed PrintScreenTest'}
    Build-Target out\UpdateWindowTest ($src+'tests\UpdateWindowTest.cs') (($app -notlike '/target:*')+@('/main:UpdateWindowTest','/define:UPDATE_WINDOW_TEST'))
    foreach($language in 'ru-RU','en-US'){
        & ".\out\UpdateWindowTest.exe" $language
        if($LASTEXITCODE){throw "Test failed UpdateWindowTest $language"}
    }
}
if($Test){
    Build-Target out\UpdatesTest @('src\Updates.cs','tests\UpdatesTest.cs') @('/main:UpdatesTest')
    & ".\out\UpdatesTest.exe"
    if($LASTEXITCODE){throw 'Test failed UpdatesTest'}
    Build-Target out\RecordingTest @('src\Tabler.cs','src\Recording.cs','src\WindowsVideo.cs','src\NvencVideo.cs','src\Sound.cs','tests\RecordingTest.cs') @('/define:RECORDING_TEST','/main:RecordingTest')
    & ".\out\RecordingTest.exe"
    if($LASTEXITCODE){throw 'Test failed RecordingTest'}
    $parts=[ordered]@{OcrTest=@('Ocr','OcrSelection','OcrAgreement','PaddleOcr');QrTest='Qr';HotkeysTest='Hotkeys';ShotsTest=@('Tabler','Shots','Editor','SmoothBorder','Palette');LensCheck='Google'}
    foreach($key in $parts.Keys){
        $inputs=@($parts[$key] | ForEach-Object {"src\$_.cs"})+@("tests\$key.cs")
        Build-Target "out\$key" $inputs @('/define:SHOTS_TEST')
        & ".\out\$key.exe"
        if($LASTEXITCODE){throw "Test failed $key"}
    }
}
if($Lab){
    Build-Target out\SearchFocusTest @('tests\SearchFocusTest.cs','tests\FixtureFocus.cs') @('/target:exe')
    Copy-Item tests\drive.hlsl out
    New-Item -ItemType Directory -Path out\warm5 -Force | Out-Null
    Copy-Item $bin\*.dll -Destination out\warm5 -Force
    Copy-Item -LiteralPath "$bin\OCR" -Destination out\warm5 -Recurse -Force
    Build-Target out\warm5\ScreenPick $src ($app+'/define:WARM_TEST')
    Build-Target out\Startup @('tests\Startup.cs','tests\FixtureFocus.cs','tests\Game.cs','tests\Telemetry.cs') @('/target:winexe')
    Build-Target out\PackageTest @('tests\PackageTest.cs','tests\FixtureFocus.cs') @('/target:winexe','/r:System.Management.dll')
    foreach($name in 'QuickDrag','VideoTest','ScrollTest','GoogleTiming'){
        Build-Target "out\$name" ($src+"tests\$name.cs"+'tests\FixtureFocus.cs') ($app+'/define:PREVIEW')
    }
    Build-Target out\FirstRun $src ($app+'/define:PREFERENCES_TEST')
    Build-Target out\PreferencesTest ($src+'tests\PreferencesTest.cs'+'tests\FixtureFocus.cs') (($app -notlike '/target:*')+@('/main:PreferencesTest','/define:PREFERENCES_TEST'))
    Build-Target out\PointerTest ($src+'tests\PointerTest.cs') ($app+'/define:PREVIEW')
    Build-Target out\NativeTest ($src+'tests\NativeTest.cs'+'tests\FixtureFocus.cs') ($app+'/define:PREVIEW')
    Build-Target out\Integrated ($src+'tests\Integrated.cs') ($app+'/define:PREVIEW')
    Build-Target out\Preview ($src+'tests\Preview.cs') ($app+'/define:PREVIEW')
    Build-Target out\Record ($src+'tests\Record.cs') ($app+'/define:PREVIEW,RECORD')
    Build-Target out\Step ($src+'tests\Step.cs') ($app+'/define:PREVIEW,RECORD,STEP')
    Build-Target out\SceneTest @('tests\SceneTest.cs','src\ObjectBounds.cs') @('/main:SceneTest')
    Build-Target out\BrowserTest ($src+'tests\BrowserTest.cs'+'tests\TranslationAppearanceTest.cs'+'tests\TranslationListsTest.cs') (($app -notlike '/target:*')+@('/main:BrowserTest','/define:UPDATE_WINDOW_TEST,BROWSER_TEST'))
    Build-Target out\TranslationPanelTest ($src+'tests\TranslationPanelTest.cs') (($app -notlike '/target:*')+@('/main:TranslationPanelTest','/define:UPDATE_WINDOW_TEST,BROWSER_TEST'))
    Build-Target out\TranslationSemanticsTest ($src+'tests\TranslationSemanticsTest.cs') (($app -notlike '/target:*')+@('/main:TranslationSemanticsTest','/define:SEMANTICS_TEST'))
    Build-Target out\DisplayLayoutTest ($src+'tests\DisplayLayoutTest.cs') (($app -notlike '/target:*')+@('/main:DisplayLayoutTest','/define:UPDATE_WINDOW_TEST'))
    Build-Target out\ScreenTextFlowTest ($src+'tests\ScreenTextFlowTest.cs') (($app -notlike '/target:*')+@('/main:ScreenTextFlowTest','/define:UPDATE_WINDOW_TEST,SCREEN_TEXT_TEST'))
    Build-Target out\ColdOcrStartupTest ($src+'tests\ScreenTextFlowTest.cs'+'tests\ColdOcrStartupTest.cs') (($app -notlike '/target:*')+@('/main:ColdOcrStartupTest','/define:UPDATE_WINDOW_TEST,SCREEN_TEXT_TEST'))
    Build-Target out\GesturePriorityTest ($src+'tests\ScreenTextFlowTest.cs'+'tests\GesturePriorityTest.cs') (($app -notlike '/target:*')+@('/main:GesturePriorityTest','/define:UPDATE_WINDOW_TEST,SCREEN_TEXT_TEST'))
    Build-Target out\PaddleLineTest @('src\PaddleOcr.cs','tests\PaddleLineTest.cs') @('/main:PaddleLineTest')
    Build-Target out\FoldOcrTest @('tests\FoldOcrTest.cs') @('/main:FoldOcrTest')
    Build-Target out\RasterTextLayoutTest ($ocr+@('src\RasterText.cs','src\RasterTextLayout.cs','tests\RasterTextLayoutTest.cs')) @('/main:RasterTextLayoutTest')
    Build-Target out\RasterTextTest @('src\RasterText.cs','tests\RasterTextTest.cs') @('/main:RasterTextTest')
    Build-Target out\SelectionTest ($ocr+'tests\SelectionTest.cs') @('/main:SelectionTest')
    Build-Target out\HybridOcrTest ($ocr+'tests\HybridOcrTest.cs') @('/main:HybridOcrTest')
    if(!$Test){Build-Target out\OcrTest ($ocr+'tests\OcrTest.cs') @('/main:OcrTest')}
    Build-Target out\SearchTransitionTest ($src+'tests\SearchTransitionTest.cs') (($app -notlike '/target:*')+@('/main:SearchTransitionTest','/define:UPDATE_WINDOW_TEST'))
    Build-Target out\DeliveryTest ($ocr+'src\Tabler.cs'+'src\Editor.cs'+'src\Shots.cs'+'src\SmoothBorder.cs'+'src\Palette.cs'+'tests\DeliveryTest.cs') @('/main:DeliveryTest','/r:Microsoft.CSharp.dll')
    foreach($name in 'DragTest','DragCadence'){
        Build-Target "out\$name" ($src+"tests\$name.cs") @('/define:PREVIEW',"/main:$name",'/resource:src\Motion.xaml,Motion.xaml')
    }
    Build-Target out\SoundProbe @('src\Tabler.cs','src\Recording.cs','src\WindowsVideo.cs','src\NvencVideo.cs','src\Sound.cs','tests\SoundProbe.cs') @('/define:RECORDING_TEST,REAL_SOUND','/main:SoundProbe')
    Build-Target out\MotionRace ($src+@('tests\MotionRace.cs','tests\Compare.cs','tests\Game.cs','tests\Telemetry.cs')) ($app+@('/define:LOAD','/main:SnipTiming'))
}
