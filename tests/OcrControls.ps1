# WPF fixtures for ScreenTextFlowTest --script-grid. Use a new folder.
param([Parameter(Mandatory)][string]$OutputFolder, [int]$Seed=41957, [switch]$Pairs)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationCore,PresentationFramework
$folder=(New-Item -ItemType Directory -Path $OutputFolder).FullName
$random=[Random]::new($Seed)
$rows=foreach($n in 0..17){
    $pair=[math]::Floor($n/2)
    $face=@('Consolas','Consolas','Consolas','Lucida Console','Courier New','Segoe UI','Tahoma','Calibri','Consolas')[$pair]
    $px=@(15,19,25,17,21,15,19,23,21)[$pair]
    $typeface=[Windows.Media.Typeface]::new($face)
    if($n -ge 16){$typeface=[Windows.Media.Typeface]::new([Windows.Media.FontFamily]::new($face),[Windows.FontStyles]::Normal,[Windows.FontWeights]::Bold,[Windows.FontStretches]::Normal)}
    $bg=[Windows.Media.Brushes]::WhiteSmoke
    $fg=[Windows.Media.Brushes]::Black
    if($n%2){$bg=[Windows.Media.Brushes]::MidnightBlue;$fg=[Windows.Media.Brushes]::AliceBlue}
    $id=$random.Next(12,99)
    $code='0x'+$random.Next(1,65536).ToString('X4')+'00'+$id
    $list=@(
        "Сбой $code", "Status $code", "HRESULT 0x00000$($id)7", "0xC0$($id)00A1",
        "Партия ФЛ-$($id)00", "Ref ZX-0$($id)07", "Объём $($id)000 МБ", "Release 4.0.$id",
        "Размер 1600х900", "Log 08:0$($id%10):40", "Заявка $($id)0008", "Версия $id.0.2",
        "Data 9$($id)199", "Серия ФЛ-$($id)99", "Ключ ФЛ-1О$id", "Артикул ПТ-3е$id",
        "Label QZ-1O$id", "Text 0xDEADBeef", "Build v1.9.$id", "Order 1e$id",
        'Откройте настройки системы', 'Проверка завершена успешно', 'Enable desktop notifications',
        'Встреча в офисе', 'Read the full report', 'Текст на русском языке'
    )
    if($Pairs){
        $list=foreach($label in @('Печать ЮБ','Номер ЧД','Макет РУ','Лист ВХ','Акт УМ','Строка НТ','Показать РД','Описание ЮС','Деталь КВ','Точка БК','Лот ЧП','Накладная СА','Поставка АС')){
            $part=$random.Next(100,999).ToString()
            $null=$random.Next(10,99) # Keep the original sequence of the paired test.
            $place=$random.Next(4)
            foreach($letter in 'О','0'){$label+'-'+$part.Insert($place,$letter)}
        }
    }
    if($list.Count -ne 26){throw 'Wrong fixture count'}
    $visual=[Windows.Media.DrawingVisual]::new()
    $dc=$visual.RenderOpen()
    $dc.DrawRectangle($bg,$null,[Windows.Rect]::new(0,0,1100,1330))
    foreach($i in 0..25){
        $line=$list[$i]
        $text=[Windows.Media.FormattedText]::new($line,[Globalization.CultureInfo]::InvariantCulture,[Windows.FlowDirection]::LeftToRight,$typeface,$px,$fg,1.0)
        $p=[Windows.Point]::new(45,(15+50*$i))
        $dc.DrawText($text,$p)
        $ink=$text.BuildGeometry($p).Bounds
        $a=[math]::Ceiling($ink.Left)+1
        $b=[math]::Floor($ink.Right)-1
        $y=[math]::Round($ink.Top+$ink.Height/2)
        if($i%4 -eq 1){$a,$b=$b,$a}
        $n,$i,$a,$y,$b,$line -join [char]9
    }
    $dc.Close()
    $frame=[Windows.Media.Imaging.RenderTargetBitmap]::new(1100,1330,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $frame.Render($visual)
    $png=[Windows.Media.Imaging.PngBitmapEncoder]::new()
    $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($frame))
    $stream=[IO.File]::Create("$folder\$n.png")
    try{$png.Save($stream)}finally{$stream.Dispose()}
}
if($rows.Count -ne 468){throw 'Incomplete fixtures'}
[IO.File]::WriteAllLines("$folder\rows.tsv",[string[]]$rows)
