# NuGet packages for RFC 5545 recurrence and time-zone handling, embedded in the single Windows executable.
param([string] $Framework)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$cache = Join-Path $PSScriptRoot 'obj\ical-cache'
[void][IO.Directory]::CreateDirectory($cache)
$packages = @(
    @('Ical.Net','5.2.4','netstandard2.0','02DD43536B9862E7E5427432EC213636B00CBE9D34435154B1E61DBFF5A9DC7B'),
    @('QRCoder','1.6.0','net40','D84BFFE9DECF1FA2B8755610407959F998209029C3B6B95A1B282CEB9983A36F'),
    @('NodaTime','3.2.2','netstandard2.0','E19001C39F8C16183093DFE78F5A4AC7A433A6A8559830F147F3DCD5980FE548'),
    @('Portable.System.DateTimeOnly','9.0.0','net462','ADE6FC4A67B94D22BEEB41771A0D3269176FC81B466566C32ED9687954483A1F'),
    @('System.Memory','4.6.0','net462','3A10042B350CE9E11A1FDF4370668CCF6A452C6FEAFCDE0A556AAA881614385A'),
    @('System.Buffers','4.6.0','net462','736425805075E8895F066B3960BB1308543F41E2A84BAA61D5AF6675192AFC97'),
    @('System.Numerics.Vectors','4.6.0','net462','7CA4B7B964361E647AF6F3610C7A8F2D834EB77AA98E25903976431EF444D475'),
    @('System.Runtime.CompilerServices.Unsafe','6.1.0','net462','372AAAA51707BA6CD2C69B2044382E0F9486C1D50D1C16E8D0E39DCCB4C8CC25')
)
Write-Output ('/reference:' + (Join-Path $Framework 'netstandard.dll'))
foreach ($p in $packages) {
    $name,$version,$target,$hash = $p
    $id = $name.ToLowerInvariant()
    $nupkg = Join-Path $cache "$id.$version.nupkg"
    if (!(Test-Path -LiteralPath $nupkg) -or (Get-FileHash -LiteralPath $nupkg).Hash -ne $hash) {
        $pending = $nupkg + '.' + [Guid]::NewGuid().ToString('N')
        try {
            [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
            Invoke-WebRequest -UseBasicParsing -Uri "https://api.nuget.org/v3-flatcontainer/$id/$version/$id.$version.nupkg" -OutFile $pending -TimeoutSec 60
            if ((Get-FileHash -LiteralPath $pending).Hash -ne $hash) { throw "Package checksum mismatch for $id $version" }
            [IO.File]::Copy($pending,$nupkg,$true)
        } finally { if ([IO.File]::Exists($pending)) { [IO.File]::Delete($pending) } }
    }
    $dll = Join-Path $cache "$name.$version.dll"
    $zip = [IO.Compression.ZipFile]::OpenRead($nupkg)
    try {
        $entry = $zip.GetEntry("lib/$target/$name.dll")
        $stream = $entry.Open()
        try { $expected = (Get-FileHash -InputStream $stream).Hash } finally { $stream.Dispose() }
        if (!(Test-Path -LiteralPath $dll) -or (Get-FileHash -LiteralPath $dll).Hash -ne $expected) {
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$dll,$true)
        }
    } finally { $zip.Dispose() }
    if ($name -in 'Ical.Net','NodaTime','Portable.System.DateTimeOnly','QRCoder') { Write-Output ('/reference:' + $dll) }
    Write-Output ('/resource:' + $dll + ',CtrlDesk.Library.' + $name + '.dll')
}
Write-Output ('/resource:' + (Join-Path $PSScriptRoot 'ThirdPartyNotices.txt') + ',CtrlDesk.Licenses.txt')

Write-Output ('/resource:' + (Join-Path $PSScriptRoot 'Source\Cities.tsv.gz') + ',CtrlDesk.Cities.tsv.gz')
Write-Output ('/reference:' + (Join-Path $Framework 'System.Device.dll'))
foreach ($name in 'System.IO.Compression.dll','System.Runtime.dll','System.Runtime.InteropServices.WindowsRuntime.dll','System.Runtime.WindowsRuntime.dll') {
    Write-Output ('/reference:' + (Join-Path $Framework $name))
}
foreach ($name in 'Windows.Foundation.winmd','Windows.Storage.winmd','Windows.Data.winmd') {
    Write-Output ('/reference:' + (Join-Path "$env:WINDIR\System32\WinMetadata" $name))
}
