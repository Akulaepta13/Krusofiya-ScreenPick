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
Add-TranslationAsset 'python-3.13.12-embed-amd64.zip' 'https://www.python.org/ftp/python/3.13.12/python-3.13.12-embed-amd64.zip' '76F238F606250C87C6BEAC75DCCD35EE99070A13490555936ABB6CB64ECCE3D0'
Add-TranslationAsset 'ct2.whl' 'https://files.pythonhosted.org/packages/47/fd/f380317a25375cbf461efd4ca766c34c73a338547280858463779735da52/ctranslate2-4.9.5-cp313-cp313-win_amd64.whl' 'D0AFB4E99871A7561D4AC2E8014B7641987F73A79C2C5A3455327F05CCF4EF42'
Add-TranslationAsset 'spm.whl' 'https://files.pythonhosted.org/packages/a3/39/41b3c56beb8ced46bfb346a638ca588741fcd10b6e1143d9143787e1c66d/sentencepiece-0.2.3-cp313-cp313-win_amd64.whl' '84E9DEF430CA8CC848B84ADB304FFB77BFF151CFC7DC66EB881F0385258F536B'
Add-TranslationAsset 'CTranslate2-LICENSE.txt' 'https://raw.githubusercontent.com/OpenNMT/CTranslate2/v4.9.5/LICENSE' '54AA79D9FE3C09E67A16DCD95B9E88676405A6EC174EFDA31036983CF7672ECB'
Add-TranslationAsset 'SentencePiece-LICENSE.txt' 'https://raw.githubusercontent.com/google/sentencepiece/v0.2.3/LICENSE' 'CFC7749B96F63BD31C3C42B5C471BF756814053E847C10F3EB003417BC523D30'
Add-TranslationAsset 'CC-BY-4.0.txt' 'https://creativecommons.org/licenses/by/4.0/legalcode.txt' '9BA9550AD48438D0836DDAB3DA480B3B69FFA0AAC7B7878B5A0039E7AB429411'
Add-TranslationAsset 'big-en-ru\model.bin' 'https://huggingface.co/NothingSoftware/opus-mt-tc-big-en-zle-ct2-int8/resolve/60e35c8d683875ff7ead041d6b9c2ef69237e4e7/model.bin' 'FBD24E6FDFA27FB69D4BBCE7968ECCEF693B7A6249EC09733269E96CF2D1A319'
Add-TranslationAsset 'big-en-ru\config.json' 'https://huggingface.co/NothingSoftware/opus-mt-tc-big-en-zle-ct2-int8/resolve/60e35c8d683875ff7ead041d6b9c2ef69237e4e7/config.json' '72901FBD8ABD89FB5CF4A388F26FC681F5C4C58A1E1A88B30B879F107270E7EE'
Add-TranslationAsset 'big-en-ru\shared_vocabulary.json' 'https://huggingface.co/NothingSoftware/opus-mt-tc-big-en-zle-ct2-int8/resolve/60e35c8d683875ff7ead041d6b9c2ef69237e4e7/shared_vocabulary.json' '558FB7414F75540FC3E9F272DAC90CB85272083014978E5A8F81C7E35AE2A49B'
Add-TranslationAsset 'big-en-ru\source.spm' 'https://huggingface.co/NothingSoftware/opus-mt-tc-big-en-zle-ct2-int8/resolve/60e35c8d683875ff7ead041d6b9c2ef69237e4e7/source.spm' '3612ABFE04BF08344BA91115F0E15E228A7A15A621EA856BFD548097DBAEB43C'
Add-TranslationAsset 'big-en-ru\target.spm' 'https://huggingface.co/NothingSoftware/opus-mt-tc-big-en-zle-ct2-int8/resolve/60e35c8d683875ff7ead041d6b9c2ef69237e4e7/target.spm' '22940E744B3A9FD166A04880938FB61F7DFA8BA4B5D2D3F6371A6C4BA8F3B019'
Add-TranslationAsset 'big-en-ru\README.md' 'https://huggingface.co/NothingSoftware/opus-mt-tc-big-en-zle-ct2-int8/resolve/60e35c8d683875ff7ead041d6b9c2ef69237e4e7/README.md' '13BDB701309D5121D3BBD829FB8B0B3E94C27C7CA018C35D4DE5BB7A8FC3E8E1'
Add-TranslationAsset 'big-ru-en\model.bin' 'https://huggingface.co/luigi000/opus-mt-tc-big-zle-en-ct2-int8/resolve/987aa3c46cf871ea683bcc7a540e3053d372cb71/model.bin' '860D99F70A826652BE43F1F79BCB6DD81E936F8CD5B27C67767B326DAA1E21A7'
Add-TranslationAsset 'big-ru-en\config.json' 'https://huggingface.co/luigi000/opus-mt-tc-big-zle-en-ct2-int8/resolve/987aa3c46cf871ea683bcc7a540e3053d372cb71/config.json' '72901FBD8ABD89FB5CF4A388F26FC681F5C4C58A1E1A88B30B879F107270E7EE'
Add-TranslationAsset 'big-ru-en\shared_vocabulary.json' 'https://huggingface.co/luigi000/opus-mt-tc-big-zle-en-ct2-int8/resolve/987aa3c46cf871ea683bcc7a540e3053d372cb71/shared_vocabulary.json' 'EE12302F160CDC16BBDF0C5EBF339D1413CA4E9285D27EE7425CBC1E99A4D86F'
Add-TranslationAsset 'big-ru-en\source.spm' 'https://huggingface.co/luigi000/opus-mt-tc-big-zle-en-ct2-int8/resolve/987aa3c46cf871ea683bcc7a540e3053d372cb71/source.spm' 'A982DBB9362861151E36B0DB1595B324CD1CE09ACF46CE1F4D6D624E11C5807F'
Add-TranslationAsset 'big-ru-en\target.spm' 'https://huggingface.co/luigi000/opus-mt-tc-big-zle-en-ct2-int8/resolve/987aa3c46cf871ea683bcc7a540e3053d372cb71/target.spm' 'E69FAED7F1E60EEC38C64CCEBA35CC4FB05EC6478082F4C8A14B141FD6596E9E'
Add-TranslationAsset 'big-ru-en\README.md' 'https://huggingface.co/luigi000/opus-mt-tc-big-zle-en-ct2-int8/resolve/987aa3c46cf871ea683bcc7a540e3053d372cb71/README.md' '28AFFB38B0043014529BD8FB139C56F81C4BC77CBB14DC821FFB807291196660'
Add-TranslationAsset 'cld.whl' 'https://files.pythonhosted.org/packages/7b/80/48e21c1c93cd375c61d3ac41737b166152cd105e653b042c401cbbb2ee91/pycld2-0.42-cp313-cp313-win_amd64.whl' '3570a6c2d9487fad4c7ac9d36e1537caca9456fccfd23ec1b87d0c7e6a544e5c'
Copy-Item -LiteralPath 'src\translate.py','docs\TRANSLATION.md' -Destination $pack -Force
& "$pack\python.exe" -I -B "$pack\translate.py" --check
if($LASTEXITCODE){throw 'Translation self-test failed'}
