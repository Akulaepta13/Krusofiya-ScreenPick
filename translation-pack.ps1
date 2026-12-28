# Called by build.ps1. Keep the two language directions in a separate portable build.
$cache='packages\mt-lab'
$pack=Join-Path $bin 'Translation'
$null=New-Item -Type Directory -Force -Path $pack,"$pack\big-en-ru","$pack\big-ru-en","$cache\big-en-ru","$cache\big-ru-en"
function Add-TranslationAsset($name,$uri,$hash){
    $path=Join-Path $cache $name
    Restore-VerifiedFile $path $uri $hash
    if($name -notmatch '\.(whl|zip)$'){
        Copy-Item -LiteralPath $path -Destination (Join-Path $pack $name) -Force
        return
    }
    $zip=[IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $path).Path)
    try{
        foreach($file in $zip.Entries){
            if(!$file.Name -or $file.FullName -match '(\.\.|^/|:|\\)'){continue}
            if($name -like '*.whl' -and $file.FullName -notmatch '^(ctranslate2|pycld2|sentencepiece|sentencepiece\.libs)/.+\.(pyd|dll|py)' -and $file.FullName -ne 'pycld2-0.42.dist-info/licenses/LICENSE'){continue}
            $output=Join-Path $pack $file.FullName
            $null=New-Item -ItemType Directory -Force -Path (Split-Path -Parent $output)
            [IO.Compression.ZipFileExtensions]::ExtractToFile($file,$output,$true)
        }
    }finally{$zip.Dispose()}
}
foreach($asset in Import-Csv -LiteralPath 'src\TranslationAssets.tsv' -Delimiter ([char]9) -Header Name,Url,Size,Sha256){
    Add-TranslationAsset $asset.Name $asset.Url $asset.Sha256
}
Copy-Item -LiteralPath 'src\translate.py','docs\TRANSLATION.md' -Destination $pack -Force
& "$pack\python.exe" -I -B "$pack\translate.py" --check
if($LASTEXITCODE){throw 'Translation self-test failed'}
