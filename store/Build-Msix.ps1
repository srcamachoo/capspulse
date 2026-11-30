param(
    [switch]$TestBuild,
    [switch]$SignLocal
)

$ErrorActionPreference = "Stop"

$storeDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$rootDir = Split-Path -Parent $storeDir
$csproj = Join-Path $rootDir "MayusIndicador\MayusIndicador.csproj"
$dotnet = Join-Path $env:LOCALAPPDATA "Microsoft\dotnet\dotnet.exe"
if (-not (Test-Path $dotnet)) { $dotnet = "dotnet" }

$sdkBin = "C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64"
if (-not (Test-Path $sdkBin)) {
    $sdkRoot = Get-ChildItem "C:\Program Files (x86)\Windows Kits\10\bin" -Directory | Sort-Object Name -Descending | Select-Object -First 1
    if (-not $sdkRoot) { throw "No se encontró Windows 10/11 SDK en C:\Program Files (x86)\Windows Kits\10\bin." }
    $sdkBin = Join-Path $sdkRoot.FullName "x64"
}
$makePri = Join-Path $sdkBin "makepri.exe"
$makeAppx = Join-Path $sdkBin "makeappx.exe"
$signTool = Join-Path $sdkBin "signtool.exe"

$identityPath = Join-Path $storeDir "store-identity.json"
$identity = Get-Content $identityPath -Raw -Encoding UTF8 | ConvertFrom-Json

if (-not $TestBuild) {
    if ($identity.IdentityName -like "REEMPLAZAR*" -or $identity.Publisher -like "*REEMPLAZAR*" -or $identity.PublisherDisplayName -like "TU_NOMBRE*") {
        throw "Falta configurar tu identidad real de Partner Center en store\store-identity.json (IdentityName, Publisher y PublisherDisplayName). Para probar el empaquetado localmente sin datos de Partner Center, ejecuta: .\store\Build-Msix.ps1 -TestBuild"
    }
} else {
    $identity.IdentityName = "DevLocal.CapsPulse"
    $identity.Publisher = "CN=CapsPulseDev"
    $identity.PublisherDisplayName = "CapsPulse Dev"
}

$stagingDir = Join-Path $storeDir "staging"
$symbolsDir = Join-Path $storeDir "symbols"
$outDir = Join-Path $storeDir "out"
$assetsSrc = Join-Path $storeDir "PackageFiles\Assets"
$manifestTemplate = Join-Path $storeDir "Package.appxmanifest.template"
$priConfig = Join-Path $storeDir "priconfig.xml"

foreach ($d in @($stagingDir, $symbolsDir, $outDir)) {
    if (Test-Path $d) { Remove-Item $d -Recurse -Force }
    New-Item -ItemType Directory -Path $d -Force | Out-Null
}

Write-Host "1/5 Publicando binario autocontenido (win-x64)..." -ForegroundColor Cyan
& $dotnet publish $csproj -c Release -r win-x64 --self-contained true -o $stagingDir `
    -p:Version=$($identity.Version) -p:FileVersion=$($identity.Version) -p:AssemblyVersion=$($identity.Version)
if ($LASTEXITCODE -ne 0) { throw "Falló dotnet publish." }

# Mover archivos PDB fuera del paquete MSIX para generar el archivo .appxsym
Get-ChildItem $stagingDir -Filter "*.pdb" -Recurse | ForEach-Object {
    Move-Item $_.FullName -Destination (Join-Path $symbolsDir $_.Name) -Force
}

Write-Host "2/5 Copiando activos visuales y generando Package.appxmanifest..." -ForegroundColor Cyan
$stagingAssets = Join-Path $stagingDir "Assets"
New-Item -ItemType Directory -Path $stagingAssets -Force | Out-Null
Copy-Item (Join-Path $assetsSrc "*") -Destination $stagingAssets -Force

function Escape-Xml([string]$val) {
    return [System.Security.SecurityElement]::Escape($val)
}

$manifestContent = Get-Content $manifestTemplate -Raw -Encoding UTF8
$manifestContent = $manifestContent `
    -replace "__IDENTITY_NAME__", (Escape-Xml $identity.IdentityName) `
    -replace "__PUBLISHER__", (Escape-Xml $identity.Publisher) `
    -replace "__VERSION__", (Escape-Xml $identity.Version) `
    -replace "__PACKAGE_DISPLAY_NAME__", (Escape-Xml $identity.PackageDisplayName) `
    -replace "__PUBLISHER_DISPLAY_NAME__", (Escape-Xml $identity.PublisherDisplayName) `
    -replace "__DEFAULT_LANGUAGE__", (Escape-Xml $identity.DefaultLanguage) `
    -replace "__DESCRIPTION__", (Escape-Xml $identity.Description)

$manifestOut = Join-Path $stagingDir "AppxManifest.xml"
[System.IO.File]::WriteAllText($manifestOut, $manifestContent, [System.Text.UTF8Encoding]::new($false))

Write-Host "3/5 Generando índice unificado de recursos (resources.pri)..." -ForegroundColor Cyan
$priStageDir = Join-Path $storeDir "pri_stage"
if (Test-Path $priStageDir) { Remove-Item $priStageDir -Recurse -Force }
New-Item -ItemType Directory -Path (Join-Path $priStageDir "Assets") -Force | Out-Null
Copy-Item $manifestOut -Destination (Join-Path $priStageDir "AppxManifest.xml") -Force
Copy-Item (Join-Path $stagingAssets "*") -Destination (Join-Path $priStageDir "Assets") -Force

& $makePri createconfig /cf $priConfig /dq $identity.DefaultLanguage /o | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Falló makepri createconfig." }

# Evitar archivos .pri divididos (scale-*.pri / language-*.pri) que solo aplican a .msixbundle
[xml]$priXml = Get-Content $priConfig -Raw -Encoding UTF8
$packagingNode = $priXml.resources.SelectSingleNode("packaging")
if ($packagingNode) {
    $null = $priXml.resources.RemoveChild($packagingNode)
}
$priXml.Save($priConfig)

& $makePri new /pr $priStageDir /cf $priConfig /mn (Join-Path $priStageDir "AppxManifest.xml") /of (Join-Path $stagingDir "resources.pri") /o
if ($LASTEXITCODE -ne 0) { throw "Falló makepri new." }
Remove-Item $priConfig, $priStageDir -Recurse -Force -ErrorAction SilentlyContinue

Write-Host "4/5 Empaquetando .msix con MakeAppx..." -ForegroundColor Cyan
$baseName = "CapsPulse_$($identity.Version)_x64"
if ($TestBuild) { $baseName += "_TEST" }
$msixPath = Join-Path $outDir "$baseName.msix"
$appxsymPath = Join-Path $outDir "$baseName.appxsym"
$msixUploadPath = Join-Path $outDir "$baseName.msixupload"

& $makeAppx pack /d $stagingDir /p $msixPath /o
if ($LASTEXITCODE -ne 0) { throw "Falló makeappx pack." }

if ($SignLocal) {
    Write-Host "    Firmando .msix localmente para pruebas..." -ForegroundColor Yellow
    $cert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert | Where-Object { $_.Subject -eq $identity.Publisher } | Select-Object -First 1
    if (-not $cert) {
        $cert = New-SelfSignedCertificate -Type Custom -Subject $identity.Publisher -KeyUsage DigitalSignature -FriendlyName "CapsPulse Local Test" -CertStoreLocation "Cert:\CurrentUser\My" -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.3", "2.5.29.19={text}")
    }
    $pfxPath = Join-Path $outDir "local_test_cert.pfx"
    $pwd = ConvertTo-SecureString -String "MayusTest123!" -Force -AsPlainText
    Export-PfxCertificate -Cert $cert -FilePath $pfxPath -Password $pwd | Out-Null
    & $signTool sign /fd SHA256 /f $pfxPath /p "MayusTest123!" $msixPath
    if ($LASTEXITCODE -ne 0) { throw "Falló signtool." }
    Remove-Item $pfxPath -Force -ErrorAction SilentlyContinue
}

Write-Host "5/5 Generando .appxsym y paquete final .msixupload..." -ForegroundColor Cyan
if ((Get-ChildItem $symbolsDir).Count -gt 0) {
    $symZip = "$appxsymPath.zip"
    Compress-Archive -Path "$symbolsDir\*" -DestinationPath $symZip -Force
    Move-Item $symZip $appxsymPath -Force
    Compress-Archive -Path $msixPath, $appxsymPath -DestinationPath "$msixUploadPath.zip" -Force
} else {
    Compress-Archive -Path $msixPath -DestinationPath "$msixUploadPath.zip" -Force
}
Move-Item "$msixUploadPath.zip" $msixUploadPath -Force

Remove-Item $stagingDir, $symbolsDir -Recurse -Force -ErrorAction SilentlyContinue

Write-Host ""
Write-Host "Paquetes generados correctamente:" -ForegroundColor Green
Get-ChildItem $outDir | Format-Table Name, Length, LastWriteTime -AutoSize
