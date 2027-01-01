param(
    [string]$Sdk = 'C:\Android\Sdk'
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$bt = Join-Path $Sdk 'build-tools\34.0.0'
$androidJar = Join-Path $Sdk 'platforms\android-34\android.jar'
$manifest = Join-Path $root 'app\src\main\AndroidManifest.xml'
$resDir = Join-Path $root 'app\src\main\res'
$srcDir = Join-Path $root 'app\src\main\java'
$tp = Join-Path $root 'thirdparty\aar_extract'
$tpJar = Join-Path $tp 'classes.jar'
$tpJniDir = Join-Path $tp 'jni'
$out = Join-Path $root 'build'

$apkName = 'VideoStudioAndroid-v2.08.apk'
$versionCode = 208
$versionName = '2.08'

foreach ($tool in @("$bt\aapt2.exe", "$bt\zipalign.exe", "$bt\apksigner.bat", $androidJar, $tpJar)) {
    if (-not (Test-Path $tool)) { throw "缺少构建依赖: $tool" }
}

Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path "$out\compiled", "$out\classes", "$out\gen", "$out\dex" | Out-Null

Write-Host '[1/6] 编译资源'
Get-ChildItem $resDir -Recurse -File | ForEach-Object {
    & "$bt\aapt2.exe" compile -o "$out\compiled" $_.FullName
    if ($LASTEXITCODE -ne 0) { throw "aapt2 compile 失败: $($_.Name)" }
}
$flatArgs = (Get-ChildItem "$out\compiled" -Filter *.flat -Recurse | ForEach-Object { $_.FullName })

Write-Host '[2/6] 链接资源'
& "$bt\aapt2.exe" link `
    -o "$out\app-unsigned.apk" `
    -I $androidJar `
    --manifest $manifest `
    --java "$out\gen" `
    --min-sdk-version 26 `
    --target-sdk-version 34 `
    --version-code $versionCode `
    --version-name $versionName `
    --auto-add-overlay `
    $flatArgs
if ($LASTEXITCODE -ne 0) { throw 'aapt2 link 失败' }

Write-Host '[3/6] 编译 Java'
$javaFiles = @()
Get-ChildItem $srcDir, "$out\gen" -Recurse -Filter *.java | ForEach-Object { $javaFiles += $_.FullName }
$cp = "$androidJar;$tpJar"
& javac -source 8 -target 8 -encoding UTF-8 -nowarn -Xlint:none -g:none `
    -classpath $cp -d "$out\classes" $javaFiles
if ($LASTEXITCODE -ne 0) { throw 'javac 编译失败' }

Write-Host '[4/6] 生成 dex（工坊代码 + ffmpegkit 类库）'
$dxJar = Join-Path $Sdk 'build-tools\28.0.3\lib\dx.jar'
$d8Jar = Join-Path $Sdk 'build-tools\34.0.0\lib\d8.jar'
& java -cp $dxJar com.android.dx.command.Main --dex --min-sdk-version=26 --output="$out\dex" "$out\classes"
if (-not (Test-Path "$out\dex\classes.dex")) { throw 'dx 未生成工坊代码 dex' }
New-Item -ItemType Directory -Force -Path "$out\dex2" | Out-Null
& java -cp $d8Jar com.android.tools.r8.D8 --min-api 26 --lib $androidJar --output "$out\dex2" $tpJar
if (-not (Test-Path "$out\dex2\classes.dex")) { throw 'd8 未生成 ffmpegkit dex' }
Copy-Item "$out\dex2\classes.dex" "$out\dex\classes2.dex" -Force

Write-Host '[5/6] 打包原生库、多 dex 并对齐'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [System.IO.Compression.ZipFile]::Open("$out\app-unsigned.apk", 'Update')
$noComp = [System.IO.Compression.CompressionLevel]::NoCompression
$opt = [System.IO.Compression.CompressionLevel]::Optimal
[System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, "$out\dex\classes.dex", 'classes.dex', $opt) | Out-Null
[System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, "$out\dex\classes2.dex", 'classes2.dex', $opt) | Out-Null
$abis = @('arm64-v8a', 'x86_64')
foreach ($abi in $abis) {
    $abiDir = Join-Path $tpJniDir $abi
    if (Test-Path $abiDir) {
        Get-ChildItem $abiDir -Filter '*.so' | ForEach-Object {
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $_.FullName, "lib/$abi/$($_.Name)", $noComp) | Out-Null
        }
    }
}
$zip.Dispose()
& "$bt\zipalign.exe" -f -p 4 "$out\app-unsigned.apk" "$out\app-aligned.apk"
if ($LASTEXITCODE -ne 0) { throw 'zipalign 失败' }

Write-Host '[6/6] 签名'
$ks = Join-Path $root 'debug.keystore'
if (-not (Test-Path $ks)) {
    & keytool -genkeypair -keystore $ks -storepass android -keypass android `
        -alias androiddebugkey -keyalg RSA -keysize 2048 -validity 10000 `
        -dname 'CN=Android Debug,O=Android,C=US' | Out-Null
}
& "$bt\apksigner.bat" sign --ks $ks --ks-pass pass:android --key-pass pass:android `
    --ks-key-alias androiddebugkey --out (Join-Path $out $apkName) "$out\app-aligned.apk"
if ($LASTEXITCODE -ne 0) { throw 'apksigner 签名失败' }

Copy-Item (Join-Path $out $apkName) (Join-Path $root $apkName) -Force
Write-Host "完成: $(Join-Path $root $apkName)"
Write-Host ("大小: {0:N2} MB" -f ((Get-Item (Join-Path $root $apkName)).Length / 1MB))
