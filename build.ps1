[CmdletBinding()]
param(
    [switch]$Test,
    [switch]$ClipboardTest,
    [switch]$Offline,
    [switch]$Package
)
$ErrorActionPreference = 'Stop'
if (@($Test,$ClipboardTest,$Package).Where({$_}).Count -gt 1) { throw 'Use one build mode at a time.' }
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$src = Join-Path $PSScriptRoot 'src'
$out = Join-Path $PSScriptRoot 'build'
$cache = Join-Path $out 'cache'
$null = New-Item -Path $cache -ItemType Directory -Force

# Pin the exact net462 binaries, including the first restore. Subsequent builds can run offline.
$packages = @(
    @('Markdig','1.8.0','6D13A6636983F70D6B3B7C314CF219A414F5394782E0DB07C0D3570ECFD7F972'),
    @('System.Memory','4.6.3','D5E8E4866F9CFA66F7765660F84B210198893E55335487AFE5EBDA342C0E913D'),
    @('System.Buffers','4.6.1','2D78D770C9CB997199154AE8C018B9F1D1EFBC86729F7264DDE6DBAD2A12CAC3'),
    @('System.Numerics.Vectors','4.6.1','20C2FA81B8C70D651099D762954F285FD4F942E63B2D7217C145DAB8D4B2F4C9'),
    @('System.Runtime.CompilerServices.Unsafe','6.1.2','08CBD7278B66F1E68425A82D4B97181A4130D93E3DD91831407ABA7212CCDACF')
)
function Get-Dependency([string]$Name,[string]$Version,[string]$Hash) {
    $file = Join-Path $cache "$Name.dll"
    if ((Test-Path -LiteralPath $file) -and (Get-FileHash -LiteralPath $file).Hash -eq $Hash) { return $file }
    if ($Offline) {throw "Missing or invalid offline dependency: $Name $Version"}
    $id = $Name.ToLowerInvariant()
    $archive = Join-Path $cache "$id.$Version.nupkg"
    $uri = "https://api.nuget.org/v3-flatcontainer/$id/$Version/$id.$Version.nupkg"
    Write-Host "Restoring $Name $Version"
    Invoke-WebRequest -UseBasicParsing -Uri $uri -OutFile $archive
    $zip = [IO.Compression.ZipFile]::OpenRead($archive)
    try {
        $entry = $zip.GetEntry("lib/net462/$Name.dll")
        if (!$entry -or $entry.Length -gt 2MB) {throw "Unexpected library in $archive"}
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$file,$true)
    } finally { $zip.Dispose() }
    if ((Get-FileHash -LiteralPath $file).Hash -ne $Hash) {throw "Dependency hash mismatch: $Name"}
    return $file
}
function Compress-Resource([string]$Path) {
    $name = [IO.Path]::GetFileName($Path)
    $file = Join-Path $cache "$name.deflate"
    $stream = [IO.File]::Create($file)
    try {
        $zip = [IO.Compression.DeflateStream]::new($stream,[IO.Compression.CompressionLevel]::Optimal)
        try {
            $data = [IO.File]::ReadAllBytes($Path)
            $zip.Write($data,0,$data.Length)
        } finally { $zip.Dispose() }
    } finally { $stream.Dispose() }
    return "/resource:$file,$name.deflate"
}
$arguments = @('/nologo','/codepage:65001','/optimize+','/platform:anycpu',"/win32icon:$src\App.ico",
    "/r:$framework\WPF\WindowsBase.dll","/r:$framework\WPF\PresentationCore.dll","/r:$framework\WPF\PresentationFramework.dll",
    "/r:$framework\System.Xaml.dll","/r:$framework\System.Windows.Forms.dll","/r:$framework\System.Drawing.dll")
foreach ($dependency in $packages) {
    $dll = Get-Dependency @dependency
    $arguments += "/r:$dll"
    $arguments += Compress-Resource $dll
}
foreach ($xaml in 'Main.xaml','History.xaml','Prompts.xaml') {
    $arguments += Compress-Resource (Join-Path $src $xaml)
}
$arguments += (Get-ChildItem -LiteralPath $src -Filter '*.cs' -File | Sort-Object Name).FullName
$examples = @('会前提要.md','进度表.csv','讨论清单.txt')
$exampleDir = Join-Path $out '示例'
$null = New-Item -ItemType Directory -Path $exampleDir -Force
foreach ($name in $examples) {
    Copy-Item -LiteralPath "$PSScriptRoot\示例\$name" -Destination $exampleDir -Force
}
if ($Test -or $ClipboardTest) {
    $name = if ($Test) {'Tests'} else {'ClipboardTests'}
    $exe = Join-Path $out "$name.exe"
    & $compiler '/target:exe' "/out:$exe" "/main:ReplyCopy.$name" @arguments "$PSScriptRoot\tests\$name.cs"
    if ($LASTEXITCODE) {throw 'Test build failed'}
    & $exe
    if ($LASTEXITCODE) {throw 'Tests failed'}
    return
}
$exe = Join-Path $out '随手复制.exe'
& $compiler '/target:winexe' "/out:$exe" @arguments
if ($LASTEXITCODE) {throw 'Build failed'}
Get-Item -LiteralPath $exe | Select-Object FullName,Length
if (!$Package) {return}
function Write-PortableZip([string]$Name,[System.Collections.IDictionary]$Files) {
    $target = Join-Path $out $Name
    $tmp = $target+'.'+[Guid]::NewGuid().ToString('N')
    $zip = [IO.Compression.ZipFile]::Open($tmp,[IO.Compression.ZipArchiveMode]::Create,[Text.Encoding]::UTF8)
    try {
        foreach ($path in $Files.Keys) {
            $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$Files[$path],$path,[IO.Compression.CompressionLevel]::Optimal)
        }
    } finally { $zip.Dispose() }
    Move-Item -LiteralPath $tmp -Destination $target -Force
    Get-FileHash -LiteralPath $target
}
# Archive only known files, never a copy of the user's working directory.
$tag = ([version](Get-Item -LiteralPath $exe).VersionInfo.FileVersion).ToString(3)
$guide = Join-Path $cache '使用说明.md'
$repo = 'https://github.com/sunyia123/SuishouCopy'
$manual = [IO.File]::ReadAllText("$PSScriptRoot\README.md") -replace '(?m)^!\[.*?\]\(docs/.*?\)\r?\n',''
$manual = $manual.Replace('(obsidian/README.md)',"($repo/blob/main/obsidian/README.md)")
foreach ($folder in 'src','tests','obsidian') {
    $manual = $manual.Replace("($folder)","($repo/tree/main/$folder)")
}
[IO.File]::WriteAllText($guide,$manual,[Text.UTF8Encoding]::new($true))
$windows = [ordered]@{'随手复制/随手复制.exe'=$exe;'随手复制/使用说明.md'=$guide}
foreach($name in 'ThirdPartyNotices.txt','LICENSE') { $windows["随手复制/$name"] = "$PSScriptRoot\$name" }
foreach($name in $examples) { $windows["随手复制/示例/$name"] = "$PSScriptRoot\示例\$name" }
$plugin = [ordered]@{'suishou-markdown-paste/LICENSE'="$PSScriptRoot\LICENSE"}
foreach($name in 'manifest.json','main.js') { $plugin["suishou-markdown-paste/$name"] = "$PSScriptRoot\obsidian\suishou-markdown-paste\$name" }
Write-PortableZip "SuishouCopy-Windows-v$tag.zip" $windows
Write-PortableZip "SuishouCopy-Obsidian-v$tag.zip" $plugin
