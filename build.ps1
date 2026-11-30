$ErrorActionPreference = 'Stop'
$game = Split-Path $PSScriptRoot
$managed = Join-Path $game 'worldbox_Data/Managed'
$sdk = (dotnet --list-sdks | Select-Object -Last 1)
if ($sdk -notmatch '^([^ ]+) \[(.+)\]') { throw 'A .NET SDK is required to rebuild BoxAI.' }
$compiler = Join-Path $Matches[2] "$($Matches[1])/Roslyn/bincore/csc.dll"
$references = 'mscorlib','netstandard','System','System.Core','Assembly-CSharp','Newtonsoft.Json',
    'UnityEngine','UnityEngine.CoreModule','UnityEngine.InputLegacyModule','UnityEngine.IMGUIModule',
    'UnityEngine.UnityWebRequestModule','UnityEngine.TextRenderingModule','UnityEngine.UI','UnityEngine.UIModule'
$arguments = foreach ($ref in $references) { '/reference:' + (Join-Path $managed "$ref.dll") }
$sources = (Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs').FullName
$destination = Join-Path $game 'worldbox_Data/StreamingAssets/mods/BoxAI.dll'
$output = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString())
New-Item -ItemType Directory -Path $output | Out-Null
$dll = Join-Path $output 'BoxAI.dll'
try {
    & dotnet $compiler /nologo /target:library /optimize+ /nostdlib+ /deterministic "/out:$dll" @arguments @sources
    if ($LASTEXITCODE -ne 0) { throw 'Compilation failed.' }
    $staged = $destination + '.' + [guid]::NewGuid().ToString('N') + '.tmp'
    try {
        [IO.File]::Copy($dll, $staged)
        if ([IO.File]::Exists($destination)) { [IO.File]::Replace($staged, $destination, [System.Management.Automation.Language.NullString]::Value) }
        else { [IO.File]::Move($staged, $destination) }
    } finally {
        if ([IO.File]::Exists($staged)) { [IO.File]::Delete($staged) }
    }
    $previous = Join-Path (Split-Path $destination) 'KingdomCouncil.dll'
    if ((Test-Path -LiteralPath $previous) -and
        [Reflection.AssemblyName]::GetAssemblyName($previous).Name -eq 'KingdomCouncil') {
        Remove-Item -LiteralPath $previous
    }
    Write-Output $destination
} finally {
    if (Test-Path -LiteralPath $dll) { Remove-Item -LiteralPath $dll }
    [IO.Directory]::Delete($output)
}
