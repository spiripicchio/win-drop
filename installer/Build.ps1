$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot '..')
$tool='work/inno/tools/ISCC.exe'
if(!(Test-Path $tool)){
    $package='work/tools.innosetup.6.7.3.nupkg'
    New-Item -ItemType Directory -Force work | Out-Null
    Invoke-WebRequest 'https://api.nuget.org/v3-flatcontainer/tools.innosetup/6.7.3/tools.innosetup.6.7.3.nupkg' -OutFile $package
    if((Get-FileHash $package).Hash -ne 'F780898E402FF80612CC8D9FCB8C6E02932BD1CB4C900FFDAA31F9341CFB49F4'){throw 'Unexpected Inno Setup download'}
    Expand-Archive -LiteralPath $package -DestinationPath work/inno
}
if((Get-AuthenticodeSignature $tool).Status -ne 'Valid'){throw 'Invalid installer compiler signature'}
New-Item -ItemType Directory -Force release | Out-Null
if(!$env:WINDROP_SKIP_PUBLISH){
    dotnet publish WinDrop -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -o work/payload
    if($LASTEXITCODE){throw 'Publish failed'}
}
$packages=if($env:NUGET_PACKAGES){$env:NUGET_PACKAGES}else{Join-Path $HOME '.nuget/packages'}
$runtime=(Get-Item 'work/payload/WinDrop.exe').VersionInfo.ProductVersion
$assets=Get-Content WinDrop/obj/project.assets.json -Raw | ConvertFrom-Json
$version=($assets.project.frameworks.PSObject.Properties.Value.downloadDependencies | Where-Object name -eq 'Microsoft.NETCore.App.Runtime.win-x64' | Select-Object -First 1).version -replace '^\[([^,]+),.*','$1'
if(!$version){throw 'No runtime pack found'}
$license=Get-Content "$packages/microsoft.netcore.app.runtime.win-x64/$version/LICENSE.TXT" -Raw
$notices=@(
    'QRCoder 1.7.0'
    $license.Replace('Copyright (c) .NET Foundation and Contributors','Copyright © 2013-2025 Raffael Herrmann. Copyright © 2024-2025 Shane Krueger.')
    (Get-Content "$packages/microsoft.toolkit.uwp.notifications/7.1.3/License.md" -Raw)
)
foreach($component in 'microsoft.netcore.app','microsoft.windowsdesktop.app','microsoft.aspnetcore.app'){
    $notices+=$component
    foreach($entry in Get-ChildItem "$packages/$component.runtime.win-x64/$version" -File -Filter '*.txt' | Where-Object Name -Match '^LICENSE|^THIRD-PARTY'){
        $notices+=Get-Content $entry.FullName -Raw
    }
}
$notices+=Get-Content "$packages/microsoft.windowsdesktop.app.runtime.win-x64/$version/LICENSE" -Raw
$notices | Set-Content work/payload/Notices.txt -Encoding utf8
& $tool /Qp installer/WinDrop.iss
if($LASTEXITCODE){throw 'Setup compilation failed'}
Compress-Archive -LiteralPath 'work/payload/WinDrop.exe','work/payload/Notices.txt','README.md' -DestinationPath release/WinDrop-1.1.0-Portable-x64.zip -CompressionLevel Fastest -Force
Get-ChildItem release -File | Select-Object Name,Length
