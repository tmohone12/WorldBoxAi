using System;
using UnityEngine;
using UnityEngine.UI;

namespace BoxAI
{
    public sealed partial class WorldBoxMod
    {
        private enum PanelTab { WorldPlayer, Landscape, Kingdoms, Creatures, Prompt, Providers }
        private PanelTab tab;
        private static readonly string[] TabNames = { "God AI", "Landscape", "Kingdoms", "Creatures", "Prompt", "Providers" };
        private readonly Vector2[] tabScroll = new Vector2[TabNames.Length];
        private PanelSkin ui;
        private Texture2D overview;
        private Color32[] terrainColors;
        private float refreshOverviewAt;
        private RectTransform inputSurface;
        private Rect previousInputBounds;
        private Sprite windowIcon;

        // WorldBox checks EventSystem.RaycastAll before applying a power to the map.
        private void SyncInputSurface(float scale)
        {
            if (!visible)
            {
                if (inputSurface != null && inputSurface.gameObject.activeSelf) inputSurface.gameObject.SetActive(false);
                return;
            }
            if (inputSurface == null)
            {
                var layer = new GameObject("BoxAI input", typeof(Canvas), typeof(GraphicRaycaster));
                layer.transform.SetParent(transform, false);
                var canvas = layer.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 32000;
                var hit = new GameObject("Panel", typeof(RectTransform), typeof(Image));
                inputSurface = (RectTransform)hit.transform;
                inputSurface.SetParent(layer.transform, false);
                inputSurface.anchorMin = inputSurface.anchorMax = inputSurface.pivot = new Vector2(0, 1);
                var graphic = hit.GetComponent<Image>();
                graphic.color = Color.clear;
                graphic.canvasRenderer.cullTransparentMesh = false;
            }
            if (!inputSurface.gameObject.activeSelf) inputSurface.gameObject.SetActive(true);
            var pixels = new Rect(bounds.position * scale, bounds.size * scale);
            if (pixels == previousInputBounds) return;
            inputSurface.anchoredPosition = new Vector2(pixels.x, -pixels.y);
            inputSurface.sizeDelta = pixels.size;
            previousInputBounds = pixels;
        }

        private void OnDestroy()
        {
            ui?.Dispose();
            if (overview != null) Destroy(overview);
        }

        private void DrawOverview(FoundingRun run, float side)
        {
            var frame = GUILayoutUtility.GetRect(side, side, GUILayout.Width(side), GUILayout.Height(side));
            if (Event.current.type != EventType.Repaint) return;
            var world = World.world;
            int width = MapBox.width, height = MapBox.height;
            if (world == null || width <= 0 || height <= 0) return;
            float ratio = Mathf.Min(1f, 96f / Mathf.Max(width, height));
            int w = Mathf.Max(1, Mathf.RoundToInt(width * ratio)), h = Mathf.Max(1, Mathf.RoundToInt(height * ratio));
            if (overview == null || overview.width != w || overview.height != h)
            {
                if (overview != null) Destroy(overview);
                overview = new Texture2D(w, h, TextureFormat.RGB24, false) { filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
                terrainColors = new Color32[w * h];
                refreshOverviewAt = 0;
            }
            if (Time.unscaledTime >= refreshOverviewAt)
            {
                for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    terrainColors[y * w + x] = world.GetTile((2 * x + 1) * width / (2 * w),
                        (2 * y + 1) * height / (2 * h)).getColor();
                overview.SetPixels32(terrainColors);
                overview.Apply(false, false);
                refreshOverviewAt = Time.unscaledTime + 3;
            }
            GUI.Box(frame, GUIContent.none, ui.Inset);
            float fit = (side - 6) / Mathf.Max(w, h);
            var map = new Rect(frame.center.x - w * fit / 2, frame.center.y - h * fit / 2, w * fit, h * fit);
            GUI.DrawTexture(map, overview);
            if (run == null) return;
            var color = GUI.color;
            foreach (long id in run.FoundedKingdoms)
            {
                var tile = world.kingdoms.get(id)?.capital?.getTile();
                if (tile == null) continue;
                float px = map.x + (tile.pos.x + 0.5f) * map.width / width;
                float py = map.yMax - (tile.pos.y + 0.5f) * map.height / height;
                GUI.color = Color.black;
                GUI.DrawTexture(new Rect(px - 3, py - 3, 6, 6), Texture2D.whiteTexture);
                GUI.color = new Color32(255, 212, 105, 255);
                GUI.DrawTexture(new Rect(px - 2, py - 2, 4, 4), Texture2D.whiteTexture);
            }
            GUI.color = color;
        }

        private void OpenTab(PanelTab target)
        {
            if (tab == target) return;
            if (tab == PanelTab.Providers) CloseCatalog();
            tab = target;
            GUI.FocusControl(null);
            if (tab == PanelTab.Providers) EditProvider(model.Active);
            if (tab == PanelTab.Creatures) nextMindRefresh = 0;
        }

        private void OnGUI()
        {
            if (!visible) { SyncInputSurface(1); return; }
            if (ui == null)
            {
                ui = new PanelSkin();
                windowIcon = SpriteTextureLoader.getSprite("ui/Icons/iconWorldInfo");
            }
            float scale = Mathf.Clamp(Mathf.Min(Screen.width / 1280f, Screen.height / 800f), 1f, 1.65f);
            scale = Mathf.Min(scale, Mathf.Min(Screen.width / 350f, Screen.height / 260f));
            float width = Screen.width / scale, height = Screen.height / scale;
            bounds.width = Mathf.Min(496, width - 10);
            bounds.height = Mathf.Min(492, height - 10);
            bounds.x = Mathf.Clamp(bounds.x, 5, width - bounds.width - 5);
            bounds.y = Mathf.Clamp(bounds.y, 5, height - bounds.height - 5);
            var matrix = GUI.matrix;
            try
            {
                GUI.matrix = matrix * Matrix4x4.Scale(new Vector3(scale, scale, 1));
                bounds = GUILayout.Window(GetInstanceID(), bounds, Draw, "", ui.Window,
                    GUILayout.Width(bounds.width), GUILayout.Height(bounds.height));
            }
            finally { GUI.matrix = matrix; SyncInputSurface(scale); }
        }

        private void Draw(int id)
        {
            GUILayout.BeginHorizontal();
            if (windowIcon != null)
            {
                var slot = GUILayoutUtility.GetRect(26, 30, GUILayout.Width(26), GUILayout.Height(30));
                var uv = UnityEngine.Sprites.DataUtility.GetOuterUV(windowIcon);
                GUI.DrawTextureWithTexCoords(new Rect(slot.x, slot.y + 3, 24, 24), windowIcon.texture,
                    new Rect(uv.x, uv.y, uv.z - uv.x, uv.w - uv.y));
                GUILayout.Space(6);
            }
            GUILayout.Label("BoxAI", ui.Title, GUILayout.Height(30));
            GUILayout.FlexibleSpace();
            if (stats != null) GUILayout.Label("Year " + stats.year, ui.Accent, GUILayout.Height(30));
            GUILayout.Space(12);
            if (GUILayout.Button(new GUIContent("Close", "Close (F8)"), ui.Button, GUILayout.Width(52)))
                visible = false;
            GUILayout.EndHorizontal();
            GUI.DragWindow(new Rect(0, 0, bounds.width - 72, 44));
            GUILayout.Space(8);
            GUILayout.BeginHorizontal();
            int perRow = bounds.width < 445 ? 3 : TabNames.Length;
            float tabWidth = (bounds.width - 26) / perRow - 4;
            for (int i = 0; i < TabNames.Length; i++)
            {
                if (i == perRow) { GUILayout.EndHorizontal(); GUILayout.BeginHorizontal(); }
                var target = (PanelTab)i;
                if (GUILayout.Button(TabNames[i], target == tab ? ui.CurrentTab : ui.Tabs, GUILayout.Width(tabWidth)) && tab != target)
                {
                    OpenTab(target);
                    GUIUtility.ExitGUI();
                }
            }
            GUILayout.EndHorizontal();
            Rule(7);
            int index = (int)tab;
            tabScroll[index] = GUILayout.BeginScrollView(tabScroll[index], false, false);
            GUILayout.BeginVertical(GUILayout.ExpandWidth(true));
            switch (tab)
            {
                case PanelTab.Landscape: DrawLandscape(); break;
                case PanelTab.WorldPlayer: DrawWorldPlayer(); break;
                case PanelTab.Prompt: DrawPrompt(); break;
                case PanelTab.Kingdoms: DrawKingdoms(); break;
                case PanelTab.Creatures: DrawCreatures(); break;
                case PanelTab.Providers: DrawProviders(); break;
            }
            GUILayout.EndVertical();
            GUILayout.EndScrollView();
            if (tab == PanelTab.Providers) DrawProviderActions();
            if (tab == PanelTab.Prompt) DrawPromptActions();
        }

        private static void Rule(float spacing = 5)
        {
            GUILayout.Space(spacing);
            var rect = GUILayoutUtility.GetRect(1, 1, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
            {
                var color = GUI.color;
                GUI.color = new Color32(76, 88, 82, 255);
                GUI.DrawTexture(rect, Texture2D.whiteTexture);
                GUI.color = color;
            }
            GUILayout.Space(spacing);
        }

        private void DetailRow(string label, string value)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, ui.Detail, GUILayout.Width(94));
            GUILayout.Label(value, ui.Body);
            GUILayout.EndHorizontal();
        }

        private void DrawDiplomacy()
        {
            GUILayout.Label("Ruler diplomacy", ui.Heading);
            if (memory == null || faulted) { GUILayout.Label(status, ui.Body); return; }
            GUILayout.Space(8);
            GUILayout.BeginVertical(ui.Card);
           
            {
                bool on = GUILayout.Toggle(memory.Enabled, "  Delegate war and peace to assigned rulers");
                if (on != memory.Enabled)
                {
                    memory.Enabled = on;
                    if (!on) CancelRequest();
                    Save();
                }
            }
            if (memory.Enabled)
            {
                GUILayout.BeginHorizontal();
                bool war = GUILayout.Toggle(memory.AllowWar, "  Declare war");
                bool peace = GUILayout.Toggle(memory.AllowPeace, "  Sign peace");
                GUILayout.EndHorizontal();
                if (war != memory.AllowWar || peace != memory.AllowPeace)
                {
                    memory.AllowWar = war;
                    memory.AllowPeace = peace;
                    CancelRequest();
                    Save();
                }
                GUILayout.Label(status, ui.Detail);
            }
            if (!WorldLawLibrary.world_law_diplomacy.isEnabled())
                GUILayout.Label("The Diplomacy world law is off.", ui.Accent);
            GUILayout.EndVertical();
            GUILayout.Space(14);
            int count = memory.Campaigns.Count;
            GUILayout.Label("War chronicle" + (count == 0 ? "" : "  ·  " + count), ui.Section);
            if (count == 0) { GUILayout.Label("Recorded wars and peace agreements will appear here.", ui.Detail); return; }
            for (int i = count - 1 - page * 8; i >= Math.Max(0, count - (page + 1) * 8); --i)
            {
                var campaign = memory.Campaigns[i];
                Rule();
                GUILayout.Label("Year " + campaign.StartYear, ui.Accent);
                GUILayout.Label(campaign.WarName, ui.Section);
                string summary = campaign.Summary();
                GUILayout.Label(summary.Substring(summary.IndexOf('\n') + 1), ui.Body);
            }
            if (count <= 8) return;
            GUILayout.BeginHorizontal();
            if (page > 0 && GUILayout.Button("Newer wars", ui.Button)) { page--; tabScroll[(int)tab] = Vector2.zero; }
            if ((page + 1) * 8 < count && GUILayout.Button("Older wars", ui.Button)) { page++; tabScroll[(int)tab] = Vector2.zero; }
            GUILayout.EndHorizontal();
        }
    }
}
