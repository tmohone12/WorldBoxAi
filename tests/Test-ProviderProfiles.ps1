$ErrorActionPreference = 'Stop'
$game = Split-Path (Split-Path $PSScriptRoot)
$managed = Join-Path $game 'worldbox_Data/Managed'
foreach ($dep in 'UnityEngine.CoreModule','UnityEngine.UnityWebRequestModule','Newtonsoft.Json') {
    [Reflection.Assembly]::LoadFrom((Join-Path $managed "$dep.dll")) | Out-Null
}
$assembly = [Reflection.Assembly]::LoadFrom((Join-Path $game 'worldbox_Data/StreamingAssets/mods/BoxAI.dll'))
$modelType = $assembly.GetType('BoxAI.ModelClient')
$providers = $assembly.GetType('BoxAI.Provider').GetField('All',[Reflection.BindingFlags]'NonPublic,Static').GetValue($null)
$legacy = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString() + '.json')
$player = $legacy + '.player'
$profileDir = $legacy + '.profiles'
$oldProfile = Join-Path $profileDir 'KingdomCouncil.provider.json'
$newProfile = Join-Path $profileDir 'BoxAI.provider.json'
$oldEndpoint = $env:WORLDBOX_AI_ENDPOINT
$oldModel = $env:WORLDBOX_AI_MODEL
try {
    $env:WORLDBOX_AI_ENDPOINT = 'http://127.0.0.1:11434/v1/chat/completions'
    $env:WORLDBOX_AI_MODEL = 'legacy-chat'
    [IO.File]::WriteAllText($legacy, '{}')
    $client = [Activator]::CreateInstance($modelType)
    $client.Configure($legacy, $player)
    if ($client.Active.Name -ne 'Custom' -or $client.Model -ne 'legacy-chat') { throw 'Legacy overrides were lost.' }

    $anthropic = $providers | Where-Object Name -eq 'Anthropic'
    $offline = $providers | Where-Object Name -eq 'Offline'
    $custom = $providers | Where-Object Name -eq 'Custom'
    $client.Select($anthropic, 'test-model', '', 'sample-session-key')
    $client.Select($offline, '', '', '')
    $reloaded = [Activator]::CreateInstance($modelType)
    $reloaded.Configure($legacy, $player)
    if ($reloaded.Selected -or $reloaded.SavedModel($anthropic) -ne 'test-model' -or $reloaded.SavedModel($custom) -ne 'legacy-chat') {
        throw 'A provider switch lost an explicit selection or a saved model.'
    }
    if ([IO.File]::ReadAllText($player).Contains('sample-session-key')) { throw 'Session key persisted.' }
    [IO.Directory]::CreateDirectory($profileDir) | Out-Null
    [IO.File]::WriteAllText($oldProfile, '{"provider":"Ollama","profiles":{"Ollama":{"model":"previous-model"}}}')
    $upgrade = [Activator]::CreateInstance($modelType)
    $upgrade.ConfigureInstallation((Split-Path $assembly.Location), $profileDir)
    if ($upgrade.Model -ne 'previous-model') { throw 'The previous player profile was not loaded.' }
    $upgrade.Select($offline, '', '', '')
    $reopened = [Activator]::CreateInstance($modelType)
    $reopened.ConfigureInstallation((Split-Path $assembly.Location), $profileDir)
    if (!(Test-Path -LiteralPath $newProfile) -or $reopened.Active.Name -ne 'Offline') {
        throw 'BoxAI did not save and prefer its new player profile.'
    }
    $memory = [Newtonsoft.Json.JsonConvert]::DeserializeObject('{"Enabled":true,"Campaigns":[]}', $assembly.GetType('BoxAI.RealmMemory'))
    if (!$memory.Enabled -or !$memory.AllowWar -or $memory.AllowPeace) { throw 'Old save permissions changed.' }
    if ($memory.KingdomTarget -ne 1 -or $memory.AllowAgeChanges -or $memory.PlayerInstructions) { throw 'Legacy worlds must start with one kingdom and read-only ages.' }
    $worldType = $assembly.GetType('BoxAI.RealmMemory')
    $timing = $memory.Timing
    foreach ($row in @(@('God',30,5),@('Assignments',15,5),@('Diplomacy',30,0))) {
        $method = $timing.GetType().GetMethod($row[0], [Reflection.BindingFlags]'Instance,NonPublic')
        if ($method.Invoke($timing, [object[]]@($true)) -ne $row[1] -or $method.Invoke($timing, [object[]]@($false)) -ne $row[2]) {
            throw "Existing-world decision interval changed for $($row[0])."
        }
    }
    $timed = [Newtonsoft.Json.JsonConvert]::DeserializeObject('{"Timing":{"GodSeconds":8,"AssignmentSeconds":3,"DiplomacySeconds":90}}', $worldType)
    if ($timed.Timing.GodSeconds -ne 8 -or $timed.Timing.AssignmentSeconds -ne 3 -or $timed.Timing.DiplomacySeconds -ne 90) {
        throw 'Independent decision intervals were lost.'
    }
    $run = [Newtonsoft.Json.JsonConvert]::DeserializeObject('{"Target":3,"Clicks":70}', $assembly.GetType('BoxAI.FoundingRun'))
    if ($run.ClickBudget -ne 72 -or $run.GroupLimit -ne 2) { throw 'Founding budget must scale with the kingdom target.' }
    $openPlay = [Newtonsoft.Json.JsonConvert]::DeserializeObject('{"KingdomTarget":0,"Founding":{"Target":0,"ContinuePlaying":true}}', $assembly.GetType('BoxAI.RealmMemory'))
    if ($openPlay.KingdomTarget -ne 0 -or $openPlay.Founding.GroupLimit -ne 8) { throw 'Open play must retain its target and access to people placement.' }
    $parser = $assembly.GetType('BoxAI.ModelReply').GetMethod('Read', [Reflection.BindingFlags]'NonPublic,Static')
    function Read-Reply($envelope) {
        $json = ConvertTo-Json -InputObject $envelope -Depth 12 -Compress
        $parser.Invoke($null, [object[]]@([string]$json)).ToString() | ConvertFrom-Json
    }
    $nano = $providers | Where-Object Name -eq 'NanoGPT'
    $client.Select($nano, 'fixture-model', '', 'fixture-key')
    $jsonRequest = $client.ChatPayload('Return JSON.', '{}') | ConvertFrom-Json
    if ($client.Endpoint -ne 'https://api.nano-gpt.com/api/v1/chat/completions' -or $jsonRequest.response_format.type -ne 'json_object') {
        throw 'NanoGPT must use its chat endpoint and request JSON by default.'
    }
    $client.Select($nano, 'fixture-model', '', '', $false)
    $client.Select($custom, 'local', 'http://127.0.0.1:1234/v1/chat/completions', '', $true)
    $reloaded.Configure($legacy, $player)
    if (!$reloaded.SavedJsonMode($custom) -or $reloaded.SavedJsonMode($nano)) { throw 'Reply format must persist per provider.' }
    $reloaded.Select($nano, 'fixture-model', '', '')
    if (($reloaded.ChatPayload('Return JSON.', '{}') | ConvertFrom-Json).response_format) { throw 'The JSON option could not be disabled.' }
    $reloaded.Select($anthropic, 'fixture-model', '', '', $true)
    $claude = $reloaded.ChatPayload('Return JSON.', '{}') | ConvertFrom-Json
    if ($claude.response_format -or !$claude.system) { throw 'Claude must keep its native request format.' }
    $lm = $providers | Where-Object Name -eq 'LM Studio'
    $groq = $providers | Where-Object Name -eq 'Groq'
    $client.Select($lm, 'local-id', '', '', $true)
    $localRequest = $client.ChatPayload('Return JSON.', '{}') | ConvertFrom-Json
    if ($client.SetupIssue() -or $client.Endpoint -ne 'http://127.0.0.1:1234/v1/chat/completions' -or
        $localRequest.response_format.json_schema.schema.type -ne 'object') { throw 'Invalid local LM Studio preset.' }
    $client.Select($groq, 'groq-id', '', 'fixture-groq', $true)
    $groqRequest = $client.ChatPayload('Return JSON.', '{}') | ConvertFrom-Json
    if ($client.SetupIssue() -or $client.Endpoint -ne 'https://api.groq.com/openai/v1/chat/completions' -or
        $groqRequest.response_format.type -ne 'json_object' -or $groq.KeyVariable -ne 'GROQ_API_KEY') { throw 'Invalid Groq preset.' }
    if ([IO.File]::ReadAllText($player).Contains('fixture-groq')) { throw 'Groq credential persisted.' }
    $inspect = '{"action":"inspect_area","arguments":{"x":12,"y":8}}'
    $wrapped = 'Here is the instruction.' + [char]10 + '```json' + [char]10 + $inspect + [char]10 + '```'
    $forms = @(
        @{ choices = @(@{ message = @{ content = $wrapped } }) }
        @{ message = @{ content = '<think>{"action":"wait"}</think>' + $inspect } }
        @{ content = @(@{type='thinking';thinking='private'}, @{type='text';text=$inspect}) }
        @{ choices = @(@{ message = @{ content = @(@{type='text';text=$inspect}) } }) }
        @{ choices = @(@{ message = @{ tool_calls = @(@{function=@{name='inspect_area';arguments='{"x":12,"y":8}'}}) } }) }
    )
    $forms += @(
        @{message=@{content='Inspecting the tile.';tool_calls=@(@{function=@{name='inspect_area';arguments=@{x=12;y=8}}})}}
        @{choices=@(@{message=@{function_call=@{name='inspect_area';arguments='{"x":12,"y":8}'}}})}
        @{content=@(@{type='thinking';thinking='internal'},@{type='tool_use';name='inspect_area';input=@{x=12;y=8}});stop_reason='tool_use'}
        @{message=@{content='<tool_call>{"name":"inspect_area","arguments":{"x":12,"y":8}}</tool_call>'}}
        @{message=@{content='{"action":"inspect_area","arguments":"{\"x\":12,\"y\":8}"}'}}
        @{message=@{content='Preamble <think>{"action":"wait"}</think>'+$inspect}}
    )
    foreach ($form in $forms) {
        $instruction = Read-Reply $form
        if ($instruction.action -ne 'inspect_area' -or $instruction.x -ne 12 -or $instruction.y -ne 8) { throw 'Wrapped action lost fields.' }
    }
    foreach ($invalid in @(
        @{message=@{content='{"action":"wait"} {"action":"build"}'}}
        @{message=@{content='{"action":"wait"} or {"action"'}}
        @{message=@{content='{"action":"wait","action":"build"}'}}
        @{message=@{content='<think>{"action":"wait"}'}}
        @{message=@{content='The world looks peaceful.'}}
        @{message=@{content='Preamble <think>{"action":"wait"}</think>'}}
        @{message=@{content='';reasoning_content='{"action":"wait"}'}}
        @{content=@(@{type='tool_use';name='wait';input=@{}},@{type='tool_use';name='wait';input=@{}})}
        @{content=@(@{type='text';text='{"action":"wait"}'},@{type='tool_use';name='inspect_area';input=@{x=12;y=8}})}
        @{stop_reason='refusal';content=@(@{type='text';text=$inspect})}
        @{message=@{tool_calls=@(@{function=@{name='inspect_area';arguments=@{action='wait'}}})}}
        @{message=@{content='{"action":"inspect_area","arguments":"cut off"}'}}
        @{choices=@(@{finish_reason='length';message=@{content=$inspect}})}
    )) {
        $rejected = $false
        try { $null = Read-Reply $invalid } catch { $rejected = $true }
        if (!$rejected) { throw 'Ambiguous or unfinished reply was accepted.' }
    }
    $voteType = $assembly.GetType('BoxAI.Vote')
    $hold = $voteType::FromContent('{"action":"hold","reason":"Keep the peace."}', 'declare')
    if ($hold.Declare -or $hold.Peace -or $hold.Reason -ne 'Keep the peace.') { throw 'Diplomacy function choice was lost.' }
    $conflict = $false
    try { $null = $voteType::FromContent('{"choice":"hold","action":"declare","reason":"Opposing choices."}', 'declare') } catch { $conflict=$true }
    if (!$conflict) { throw 'Conflicting diplomacy choices must be rejected.' }
    $internal = [Reflection.BindingFlags]'NonPublic,Static'
    $catalogUrl = $modelType.GetMethod('CatalogUrl', $internal)
    $listModels = $modelType.GetMethod('ReadModelList', $internal)
    function Get-CatalogUrl($provider, $endpoint, $cursor) {
        $catalogUrl.Invoke($null, [object[]]@($provider.PSObject.BaseObject, $endpoint, $cursor))
    }
    $ollama = $providers | Where-Object Name -eq 'Ollama'
    if ((Get-CatalogUrl $ollama '' $null) -ne 'http://127.0.0.1:11434/api/tags' -or
        (Get-CatalogUrl $nano '' $null) -ne 'https://api.nano-gpt.com/api/v1/models' -or
        (Get-CatalogUrl $anthropic '' 'id/2') -notlike '*after_id=id%2F2' -or
        (Get-CatalogUrl $custom 'https://example.org/team/v1/chat/completions/' $null) -ne 'https://example.org/team/v1/models') {
        throw 'A model catalog was routed to the wrong endpoint.'
    }
    foreach ($url in 'http://example.org/v1/chat/completions','https://example.org/vendor-chat','https://example.org/v1/chat/completions?token=test') {
        if (Get-CatalogUrl $custom $url $null) { throw 'Catalog should leave this custom endpoint to manual entry.' }
    }
    $argsList = [object[]]@('{"models":[{"name":"orca:latest"},{"name":"other:8b"},{"name":"orca:latest"}]}',$true,$null)
    if ((($listModels.Invoke($null, $argsList)) -join ',') -ne 'orca:latest,other:8b') { throw 'Installed Ollama IDs were lost.' }
    $argsList = [object[]]@('{"has_more":true,"last_id":"next","data":[{"id":"valid/Chat"},{"id":""},{"id":123}]}',$false,$null)
    if ((($listModels.Invoke($null, $argsList)) -join ',') -ne 'valid/Chat' -or $argsList[2] -ne 'next') { throw 'Paged catalog parsing failed.' }

    $retryType = $assembly.GetType('BoxAI.ProviderRetry')
    $retry = [Activator]::CreateInstance($retryType, $true)
    $delay = $retryType.GetMethod('Delay', [Reflection.BindingFlags]'Instance,NonPublic')
    $deadline = $retryType.GetProperty('Until', [Reflection.BindingFlags]'Instance,NonPublic')
    $now = [DateTimeOffset]::Parse('2026-01-01T09:00:00Z')
    foreach ($seconds in 15,30,60,120,120) {
        $delay.Invoke($retry, [object[]]@('bogus', $now))
        if ($deadline.GetValue($retry) -ne $now.AddSeconds($seconds)) { throw 'Fallback retry interval did not increase as expected.' }
        $now = $now.AddSeconds($seconds)
    }
    $delay.Invoke($retry, [object[]]@('40', $now))
    $delay.Invoke($retry, [object[]]@('2', $now))
    if ($deadline.GetValue($retry) -ne $now.AddSeconds(40)) { throw 'A shorter concurrent reply overrode the longer wait.' }
    $date = $now.AddHours(1)
    $delay.Invoke($retry, [object[]]@($date.ToString('r'), $now))
    if ($deadline.GetValue($retry) -ne $date) { throw 'Retry-After HTTP date was ignored.' }
    Write-Output 'Provider profiles, catalogs, retry intervals, reply formats, diplomacy, and legacy saves passed.'
} finally {
    $env:WORLDBOX_AI_ENDPOINT = $oldEndpoint
    $env:WORLDBOX_AI_MODEL = $oldModel
    foreach ($file in $legacy,$player,$oldProfile,$newProfile) {
        if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file }
    }
    if (Test-Path -LiteralPath $profileDir) { [IO.Directory]::Delete($profileDir) }
}
