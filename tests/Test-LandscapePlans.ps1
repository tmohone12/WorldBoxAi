$ErrorActionPreference = 'Stop'
$game = Split-Path (Split-Path $PSScriptRoot)
$managed = Join-Path $game 'worldbox_Data/Managed'
foreach ($dep in 'UnityEngine.CoreModule','Newtonsoft.Json') {
    [Reflection.Assembly]::LoadFrom((Join-Path $managed "$dep.dll")) | Out-Null
}
$assembly = [Reflection.Assembly]::LoadFrom((Join-Path $game 'worldbox_Data/StreamingAssets/mods/BoxAI.dll'))
$flags = [Reflection.BindingFlags]'Instance,NonPublic'
$read = $assembly.GetType('BoxAI.LandscapePlan').GetMethod('Read', [Reflection.BindingFlags]'Static,NonPublic')
$footprint = $assembly.GetType('BoxAI.LandscapeFootprint')
$constructor = $footprint.GetConstructors($flags)[0]
$cell = $footprint.GetMethod('Cell', $flags)
$count = $footprint.GetField('Count', $flags)
$terrain = [Collections.Generic.HashSet[string]]::new([string[]]@('tile_soil','tile_mountains'))
$biomes = [Collections.Generic.HashSet[string]]::new([string[]]@('biome_grass'))
$events = [Collections.Generic.HashSet[string]]::new([string[]]@('meteorite','earthquake'))

function Read-Plan([string]$layers, [bool]$repaint) {
    $reply = [Newtonsoft.Json.Linq.JObject]::Parse('{"layers":[' + $layers + ']}')
    return ,$read.Invoke($null, [object[]]@($reply,$repaint,$terrain,$biomes,$events))
}
function Get-Cells($layer) {
    # An off-square map catches accidental use of the width for vertical coordinates or brush radius.
    $shape = $constructor.Invoke([object[]]@($layer,81,21))
    $cells = [Collections.Generic.HashSet[string]]::new()
    for ($i=0; $i -lt $count.GetValue($shape); $i++) {
        $parameters = [object[]]@($i,0,0)
        if ($cell.Invoke($shape, $parameters)) {
            $x,$y = $parameters[1],$parameters[2]
            if ($x -lt 0 -or $x -ge 81 -or $y -lt 0 -or $y -ge 21) { throw 'Shape escaped map bounds.' }
            if (!$cells.Add("$x,$y")) { throw 'Repeated cell in layer.' }
        }
    }
    return ,$cells
}
$fill = '{"shape":"fill","power":"tile_soil"}'
$path = '{"shape":"path","power":"tile_soil","biome":"biome_grass","radius":10,"points":[[0,50],[100,50]]}'
$triangle = '{"shape":"polygon","power":"tile_mountains","points":[[0,0],[100,0],[0,100]]}'
$event = '{"shape":"event","power":"earthquake","points":[[100,100]]}'
$plan = Read-Plan "$fill,$path,$triangle,$event" $true
if ((Get-Cells $plan[0]).Count -ne 1701) { throw 'Fill missed cells.' }
$river = Get-Cells $plan[1]
if ($river.Count -ne 405 -or !$river.Contains('80,12') -or $river.Contains('40,13')) { throw 'Incorrect river width.' }
$region = Get-Cells $plan[2]
if (!$region.Contains('40,10') -or !$region.Contains('0,20') -or $region.Contains('41,10')) { throw 'Incorrect polygon boundary.' }
if (!(Get-Cells $plan[3]).SetEquals([string[]]@('80,20'))) { throw 'Event missed the requested corner.' }
foreach ($case in @(
    @{layers=$fill;repaint=$false}, @{layers=$path;repaint=$true},
    @{layers="$path,$fill";repaint=$false}, @{layers=$path.Replace('100,50','101,50');repaint=$false},
    @{layers=$event.Replace('earthquake','unknown');repaint=$false},
    @{layers=$path.Replace('tile_soil','tile_mountains');repaint=$false}
)) {
    $rejected = $false
    try { $null = Read-Plan $case.layers $case.repaint }
    catch { if ($_.Exception.GetBaseException() -is [FormatException]) { $rejected = $true } else { throw } }
    if (!$rejected) { throw "Invalid plan accepted: $($case.layers)" }
}
Write-Output 'Landscape geometry and plan validation passed.'

