# BoxAI

**In development.** BoxAI is a WorldBox mod for Windows, tested with Steam build 19962337. The game loads the mod through its experimental DLL loader.

BoxAI plays WorldBox as an autonomous world player. Give it instructions for the current world, choose how many kingdoms to establish, and let it use player powers, select people, and respond to events as the world develops.

To install from source, follow the [build instructions](#build).

Restart WorldBox with Experimental Mode enabled and open a world. In **F8 → Prompt**, enter instructions and a kingdom target, then click **Apply to this world**. For example, set the target to **3** and write “Found three kingdoms far apart. Keep them at peace and check their capitals after each age change.” Choose a model in **Providers** to follow free-text instructions.

Set the target to **0** for open play. For example, write “Watch the kingdoms already here. When the age changes, tell me the new age and what happened most recently.” BoxAI can leave short notes in **God AI → Recent actions**. Open play continues until you stop it.

In **God AI**, choose **Keep playing** for continuous control or **End run** to stop at the selected target. Click **Start God AI** and unpause. The counter tracks distinct new kingdoms confirmed through settlers BoxAI placed. Existing kingdoms are available for inspection and diplomacy. A gold marker shows each confirmed kingdom's current capital. **Stop God AI** ends the run.

![BoxAI showing a controlled creature and its live task](preview.png)

## Assign kingdoms and creatures

In **F8 → Kingdoms**, click **Assign** beside up to ten living kingdoms. Each ruler can choose a native initiative, manage city construction, move its capital, transfer supplies, or wait. WorldBox checks resources, world laws, leadership, and available plots. The kingdom limit covers simultaneous assignments. You can release one and assign another.

In **Creatures**, select a living creature on the map and click **Assign**. **Show neurons** lists the decisions registered for that creature. Its controller can switch individual neurons on or off, fire an eligible neuron as a native task, or issue an available possession action such as jumping, dashing, talking, kicking, or attacking a target. WorldBox checks the species, target, and game state. Releasing the creature restores the neuron switches BoxAI changed.

Click **Orders** beside an assigned kingdom or creature to give it individual instructions. For example, one kingdom can be ordered to develop its capital and another to seek peace. **Apply orders** updates that assignment for its next decision and cancels any reply already pending for it. The world prompt still applies to every controller. Each assignment keeps its eight most recent results, including diplomatic decisions for kingdoms. The orders and turn history travel with the world save until you release that assignment.

Assignments belong to the current world. Kingdoms and creatures take turns in one queue. With a model connected, the default is one decision every 15 real seconds while the simulation runs. Their latest results appear beside their names. They also run when God AI is stopped. Offline chooses native plots, construction, and creature decisions locally. With a provider selected, each controller receives the world prompt, age, and recent events.

## Build a landscape from a prompt

Open **F8 → Landscape**, select a configured model in **Providers**, and describe the geography you want. **Sculpt** edits the planned shapes in the current world. **Repaint whole map** first paints every tile with a base terrain and then adds the features. Repainting can affect existing settlements and creatures.

For example, choose **Repaint whole map** and enter “Make a deep ocean with three crescent islands. Give each a sandy coast, grassy lowlands and a mountain ridge. Cut a winding river through the largest island.” Click **Build landscape**. The model receives a terrain survey, settlement locations and the powers available in this installation. It plans the layers in one reply. Unpause WorldBox to watch BoxAI paint them in order. The Landscape panel shows a live map and progress. **Stop building** keeps the finished terrain. **Resume previous job** continues from the saved position, including after a normal world save and reload.

For an event, try “After building the island, drop a meteor off its east coast and trigger an earthquake on the northern ridge.” Events run in order at the planned locations. You can also give God AI a normal world prompt asking it to trigger a meteor strike or earthquake, or to start a local sculpting job. The dedicated Landscape panel can run while God AI is stopped.

## Decision timing

Open **F8 → Prompt → Decision timing**. Set a minimum number of real seconds for God AI, the kingdom and creature queue, and diplomacy, then click **Apply to this world**. A blank field or zero uses the default. With a provider, the defaults are **30 / 15 / 30 seconds**. Offline, God AI and assignments default to **5 seconds**, and diplomacy checks each new world year. Diplomacy always requires an eligible situation and a new year. Provider delays and slow replies can lengthen a turn.

The queue interval is shared by all assignments. With ten eligible kingdoms and no assigned creatures, a 15-second queue means approximately **150 seconds per kingdom**. Editing only timing preserves a pending decision. The next start uses the new interval measured from the last attempt. The settings are saved with the world and appear in each model's observations.

## What the world player can do

Every world-player turn receives your applied instructions, the current age, age-cycle speed and pause state, upcoming age slots, and the 20 newest native WorldBox events. Event records include their game date, localized text, type, and any recorded location or entity IDs. BoxAI can page through older entries available in the game history. **Prompt → Show recent world events** previews the same recent entries. The action journal in God AI records BoxAI's own moves.

BoxAI can browse every page of kingdoms, inspect a capital and its ruler, and keep that kingdom selected while choosing a diplomatic partner from another page. Enable **Allow AI to advance, pause, or resume ages** and apply the change to give the model those additional actions. Changes to the prompt or controls take effect on the next decision and are retained when you save the world.

Select a model in **F8 → Providers** to give it control of the map. Each turn it sees a terrain survey, available power IDs, nearby people, kingdom relations and recent actions. It can inspect a region, choose a species and settlement site, use a map power at coordinates, select a living person, give the selected person a move order, or wait. Tile observations include terrain, water, fire, buildings and claims. Selecting a person exposes their health, profession, job and current task.

The mod builds its power list from this installation's selectable game buttons. It supports creature spawning, terrain painting, drops, clouds, tile tools and two-kingdom actions. **Whisper of War** and **Unity** use the game's two clicks on capital territory. Actual declarations appear in the war chronicle. The game handles each effect, including brush size, unit movement, settlement formation and diplomacy. 

After inspecting a kingdom, God AI can browse its cities and see population, housing, warriors, food, and stored resources. It can supply a listed city through a native stockpile. An assigned ruler can transfer existing goods between two of its own cities. Both decisions recheck ownership, resource availability, and the destination at execution. An action reports the amount the city actually received.

God AI and an assigned ruler can both inspect an individual city. The next turn shows its buildings, active construction, leader, last known loyalty, and projects allowed by its architecture and development. Each project lists its cost and whether the city can afford it. The model can request a particular building or upgrade. WorldBox chooses the site and charges the city when the project succeeds. Either controller can also move a kingdom's capital to another listed city it still owns.

For example, in **Kingdoms → Orders**, write “Inspect our most crowded city. If it can build housing, start a house. If it needs materials, transfer them from a city with a surplus.” The ruler can work through that instruction across its scheduled turns. Its **Orders** screen shows the inspected city, active project, and recent decisions. God AI can take the same actions from the world prompt after inspecting the kingdom.

Open **God AI → View god powers** for the live catalog. The model can cast blessings, spawn disasters, use explosions, and choose a brush for a single action. It can copy terrain between two tiles, move creatures with the magnet, flick a unit, and roll a boulder. It can search the structure catalog and place a building on an eligible tile. City buildings need a suitable tile in a city. It can also switch world laws, assign or release controllers, and direct individual creatures. When Crabzilla is active, God AI can walk it toward a tile, aim and fire its beams, or release control. A player movement or mouse press ends the AI gesture. Game dialogs, save management and hotkeys remain player controls.

Founding succeeds when a settler the AI placed joins a city belonging to a newly created kingdom. The panel records the kingdom, city and settler ID. Save normally to keep the active goal, founding record and recent actions with that world. Reloading an active world resumes play when unpaused. A pending provider reply is discarded on a world or provider change.

**Offline** follows the numeric target on habitable land. It favors sites away from existing capitals and rotates through available peoples. A connected model follows free-text instructions and can keep taking actions after reaching the target. Each request asks for one action. By default God AI requests start at least 30 real seconds apart during a run. **End run** allows 24 settler clicks and 30 simulation years per requested kingdom, pooled across the run.

## Choose a provider

1. Open **F8 → Providers** and choose a service. For a private catalog, enter a session key or supply its environment variable. NanoGPT and OpenRouter allow browsing their public catalogs before entering a key.
2. Click **Browse models**, search by name, and select a chat model. Ollama lists its installed models. You can also type the exact model ID. For a custom URL ending in `/chat/completions`, BoxAI checks the matching `/models` endpoint. Click **Apply provider** to activate your selection across worlds. Applying cancels outstanding AI decisions.
3. Click **Test active provider** to send a fictional map observation. The test asks the model to inspect one tile and validates the coordinates. Hosted providers can charge for this request. The test never changes a world.

| Provider | Credential | Connection |
| --- | --- | --- |
| Offline | None | Built-in strategy runs on your machine |
| Ollama | None | Local Ollama server on port 11434, native chat API |
| OpenAI | `OPENAI_API_KEY` | OpenAI Chat Completions |
| Anthropic | `ANTHROPIC_API_KEY` | Claude Messages |
| Gemini | `GEMINI_API_KEY` | Google Gemini OpenAI-compatible endpoint |
| OpenRouter | `OPENROUTER_API_KEY` | Model ID from OpenRouter |
| DeepSeek | `DEEPSEEK_API_KEY` | DeepSeek Chat Completions |
| NanoGPT | `NANOGPT_API_KEY` | NanoGPT Chat Completions |
| Groq | `GROQ_API_KEY` | GroqCloud Chat Completions |
| LM Studio | Optional `LM_API_TOKEN` | Local server on port 1234, using the model identifier shown in LM Studio |
| Custom | Optional `WORLDBOX_AI_KEY` | Full chat-completions URL on HTTPS or loopback HTTP |

If a provider returns HTTP 429 or 503, BoxAI pauses new requests to that endpoint for God AI, rulers, creatures, the model browser, and the provider test. **Providers** shows the remaining wait. BoxAI follows the provider’s `Retry-After` time. Without a usable hint, consecutive failures wait 15, 30, 60, then 120 seconds. Controllers resume on their normal turn schedule. The wait follows that endpoint across world and model changes during the game session.

The active service, model selections and custom URL are saved in `%USERPROFILE%\AppData\LocalLow\mkarpenko\WorldBox\BoxAI.provider.json`. Keys typed in F8 stay in memory for the current service and game session. Use the environment variable if you want the key to be available on later launches. Restart Steam if it needs to inherit a newly set environment variable.

BoxAI reads an existing Kingdom Council provider profile until you save a BoxAI profile. With no player profile it checks the packaged defaults and honors the legacy `WORLDBOX_AI_ENDPOINT` and `WORLDBOX_AI_MODEL` overrides. Saving a selection in F8 creates the player-specific configuration. Offline remains the default for an unconfigured installation.

God AI sends a map survey, available powers, visible people, kingdoms and recent actions. Delegated diplomacy sends the eligible ruler’s choices, military strength, opinion and recent conflicts. The F8 panel shows the result of each decision.

**Request JSON replies** asks a compatible chat endpoint to return a JSON object. The setting is saved per provider and defaults on for NanoGPT. If your model rejects that format, turn it off and apply the provider. Ollama requests its native JSON format. In **Providers → Recent model replies**, the latest eight results for this world identify the controller and the outcome. Account, rate-limit, model, and connection errors include a suggested fix.

Provider tests and all three controllers read single actions from plain JSON, Markdown-wrapped JSON, provider text blocks, or a single function call. BoxAI accepts object or string arguments, Claude tool-use blocks, and named action wrappers. It identifies replies that consist entirely of reasoning. A truncated, empty, or ambiguous response leaves the simulation running. The panel gives the reason and the controller can try again on its next turn.

## Inspect a creature

Select a living unit in WorldBox and open **F8 → Creatures**. The selected creature's health, hunger, combat state, profession, last decision, job, task and action slot refresh twice per second while this tab is visible. It also shows up to eight distinct entries from the actor-specific decision list. The game adds other candidates from its shared lists and creature asset during a decision.

Below the selection, the panel shows the ruler observations from the latest diplomatic decision in this world. These are snapshots from the year shown. The selected model receives observations of the acting ruler and the rival ruler when present. Selecting a different creature only changes the local inspector. The existing offline voting rules still use their strategic inputs.

### How WorldBox chooses creature behavior

On Steam build 19962337, `Actor.nextJobActor` chooses a job from the creature asset using life stage, sapience, city membership and profession. For example, a city's warrior draws from the attacker jobs. The `unit_citizen` job includes a `make_decision` task. Its behavior queues the actor for a decision update.

`UtilityBasedDecisionSystem.useOn` assembles candidates from the applicable shared lists, the creature asset and the actor's registered decisions. Traits, professions, culture, equipment and other memberships can contribute. During gameplay the system checks disabled entries, cooldowns, situational requirements and launch checks. Normally it keeps the highest eligible priority layer. Some actors can sometimes skip that priority restriction.

Within the candidate pool, WorldBox uses a fixed or actor-dependent weight for each option. It draws randomly with probability proportional to the exponential of that weight. The chosen decision enters cooldown. `DecisionHelper.makeDecisionFor` installs its task, using the decision ID when there is no separate task ID.

`AiSystemActor` then runs the task's individual behaviors. For example, the native hunter job includes `do_hunting`, whose steps find prey, approach it, attack and deliver resources. A behavior can advance, repeat, step back, restart or stop. A scheduled task or a reaction such as fleeing can change what runs next. The profession, job, last decision and action slot therefore answer different questions about the same creature. An empty slot can be a normal transition between steps.

The inspector reads existing state on the simulation thread. Running the game's decision evaluator to answer an observation could consume a random draw or set a cooldown. Diplomacy requests carry plain values from the observation. WorldBox continues to execute movement, combat and task changes locally.

## Optional ruler diplomacy

Open **F8 → Kingdoms → Diplomacy and war history** and enable **Delegate war and peace to assigned rulers**. Choose **Declare war**, **Sign peace**, or both, and leave the Diplomacy world law on. This can run alongside God AI and the creature controllers.

Once per world year, an eligible ruler gets a turn. For a declaration, WorldBox picks an eligible rival and the ruler weighs military strength, opinion and recent wars between the two kingdoms. A declaration uses normal WorldBox diplomacy, including alliance participation.

For peace, the main attacking ruler can continue a campaign or end it for all participants. Only an active war old enough for the game's peace mechanic and of a type that allows peace is eligible. The offline strategy considers the duration, casualties and remaining forces. A model receives those same facts. If leadership changes, the world changes or the decision becomes invalid while a model is answering, the vote is discarded.

The chronicle records the original ruler, rival, declaration reason and eventual outcome. When a ruler signs peace, it also records who signed and why, including for wars started by ordinary WorldBox diplomacy. Save the world normally to keep the chronicle and the delegation switches. Existing worlds retain their recorded wars and declaration permissions. Peace decisions start off.

## Build

Install a .NET SDK and Git. Close WorldBox and run these commands in PowerShell from the installation folder containing `worldbox.exe`.

```powershell
git clone https://github.com/tmohone12/WorldBoxAi.git BoxAI
./BoxAI/build.ps1
```

For later builds, run `./BoxAI/build.ps1` from the game root. It compiles against your installed game assemblies and writes `worldbox_Data/StreamingAssets/mods/BoxAI.dll`. Start WorldBox with Experimental Mode enabled, open a world, and press **F8**.

Run the automated checks against the installed mod in the same PowerShell window.

```powershell
./BoxAI/tests/Test-LandscapePlans.ps1
./BoxAI/tests/Test-ProviderProfiles.ps1
```
