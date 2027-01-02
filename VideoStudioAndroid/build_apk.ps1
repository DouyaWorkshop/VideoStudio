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

$apkName = 'VideoStudioAndroid-v2.29.apk'
$versionCode = 229
$versionName = '2.29'

$d8Jar = Join-Path $bt 'lib\d8.jar'
$jm = Get-Command javac -ErrorAction SilentlyContinue
$jv = Get-Command java -ErrorAction SilentlyContinue
if (-not $jm) { throw '缺少 JDK：找不到 javac（请安装 JDK 17 或 11 并加入 PATH）' }
if (-not $jv) { throw '缺少 JDK：找不到 java（请安装 JDK 17 或 11 并加入 PATH）' }
if (-not (Get-Command keytool -ErrorAction SilentlyContinue)) { throw '缺少 JDK：找不到 keytool' }

foreach ($tool in @("$bt\aapt2.exe", "$bt\zipalign.exe", "$bt\apksigner.bat", $androidJar, $tpJar, $d8Jar)) {
    if (-not (Test-Path -LiteralPath $tool)) { throw "缺少构建依赖: $tool" }
}
foreach ($abi in @('arm64-v8a', 'x86_64')) {
    $soDir = Join-Path $tpJniDir $abi
    if (-not (Test-Path -LiteralPath $soDir)) { throw "缺少原生库目录: $soDir" }
    $soCount = @(Get-ChildItem -LiteralPath $soDir -Filter '*.so' -File).Count
    if ($soCount -eq 0) { throw "原生库目录里没有 .so 文件: $soDir" }
}

Remove-Item -LiteralPath $out -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path "$out\compiled", "$out\classes", "$out\gen", "$out\dex" | Out-Null

Write-Host '[1/6] 编译资源'
Get-ChildItem -LiteralPath $resDir -Recurse -File | ForEach-Object {
    & "$bt\aapt2.exe" compile -o "$out\compiled" $_.FullName
    if ($LASTEXITCODE -ne 0) { throw "aapt2 compile 失败: $($_.Name)" }
}
$flatArgs = @(Get-ChildItem -LiteralPath "$out\compiled" -Filter *.flat -Recurse | ForEach-Object { $_.FullName })
if ($flatArgs.Count -eq 0) { throw '资源编译后没有生成 .flat 文件' }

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
    @flatArgs
if ($LASTEXITCODE -ne 0) { throw 'aapt2 link 失败' }

Write-Host '[3/6] 编译 Java'
$javaFiles = @()
Get-ChildItem -LiteralPath $srcDir, "$out\gen" -Recurse -Filter *.java | ForEach-Object { $javaFiles += $_.FullName }
$cp = "$androidJar;$tpJar"
# 必须带 -parameters：新版 javac 给匿名内部类生成“无名参数”的 MethodParameters，d8 会内部报错 NPE
& javac -source 8 -target 8 -parameters -encoding UTF-8 -nowarn -Xlint:none `
    -classpath $cp -d "$out\classes" @javaFiles
if ($LASTEXITCODE -ne 0) { throw 'javac 编译失败' }

Write-Host '[4/6] 生成 dex（工坊代码 + ffmpegkit 类库，统一用 d8）'
$classFiles = @(Get-ChildItem -LiteralPath "$out\classes" -Recurse -Filter *.class -File | ForEach-Object { $_.FullName })
if ($classFiles.Count -eq 0) { throw 'javac 没有产出任何 class 文件' }
& java -cp $d8Jar com.android.tools.r8.D8 --min-api 26 --lib $androidJar `
    --output "$out\dex" @classFiles $tpJar
if ($LASTEXITCODE -ne 0) { throw 'd8 生成 dex 失败' }
$dexFiles = @(Get-ChildItem -LiteralPath "$out\dex" -Filter 'classes*.dex' -File | Sort-Object Name)
if ($dexFiles.Count -eq 0) { throw 'd8 没有生成 classes.dex' }

Write-Host '[5/6] 打包原生库、多 dex 并对齐'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [System.IO.Compression.ZipFile]::Open("$out\app-unsigned.apk", 'Update')
try {
    $noComp = [System.IO.Compression.CompressionLevel]::NoCompression
    $opt = [System.IO.Compression.CompressionLevel]::Optimal
    $idx = 1
    foreach ($dex in $dexFiles) {
        $entryName = if ($idx -eq 1) { 'classes.dex' } else { "classes$idx.dex" }
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $dex.FullName, $entryName, $opt) | Out-Null
        $idx++
    }
    foreach ($abi in @('arm64-v8a', 'x86_64')) {
        $abiDir = Join-Path $tpJniDir $abi
        Get-ChildItem -LiteralPath $abiDir -Filter '*.so' -File | ForEach-Object {
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $_.FullName, "lib/$abi/$($_.Name)", $noComp) | Out-Null
        }
    }
} finally {
    $zip.Dispose()
}
& "$bt\zipalign.exe" -f -p 4 "$out\app-unsigned.apk" "$out\app-aligned.apk"
if ($LASTEXITCODE -ne 0) { throw 'zipalign 失败' }
& "$bt\zipalign.exe" -c -p 4 "$out\app-aligned.apk"
if ($LASTEXITCODE -ne 0) { throw 'zipalign 校验失败' }

Write-Host '[6/6] 签名'
$ks = Join-Path $root 'debug.keystore'
if (-not (Test-Path -LiteralPath $ks)) {
    & keytool -genkeypair -keystore $ks -storepass android -keypass android `
        -alias androiddebugkey -keyalg RSA -keysize 2048 -validity 10000 `
        -dname 'CN=Android Debug,O=Android,C=US' | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'keytool 生成调试签名失败' }
}
& "$bt\apksigner.bat" sign --ks $ks --ks-pass pass:android --key-pass pass:android `
    --ks-key-alias androiddebugkey --out (Join-Path $out $apkName) "$out\app-aligned.apk"
if ($LASTEXITCODE -ne 0) { throw 'apksigner 签名失败' }
& "$bt\apksigner.bat" verify (Join-Path $out $apkName)
if ($LASTEXITCODE -ne 0) { throw 'apksigner 签名校验失败' }

Copy-Item -LiteralPath (Join-Path $out $apkName) (Join-Path $root $apkName) -Force
Write-Host "完成: $(Join-Path $root $apkName)"
Write-Host ("大小: {0:N2} MB" -f ((Get-Item -LiteralPath (Join-Path $root $apkName)).Length / 1MB))
