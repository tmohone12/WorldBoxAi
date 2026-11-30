using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace BoxAI
{
    public sealed partial class WorldBoxMod
    {
        private Provider editing = Provider.All[0];
        private string editModel = "", editEndpoint = "", editKey = "", providerStatus = "";
        private UnityWebRequest providerTest;
        private bool editJsonMode, showReplies;
        private readonly List<string> recentReplies = new List<string>();

        private void RememberReply(string controller, string outcome)
        {
            recentReplies.Insert(0, controller + " · " + outcome);
            if (recentReplies.Count > 8) recentReplies.RemoveAt(8);
        }

        private void EditProvider(Provider p)
        {
            CloseCatalog();
            editing = p;
            editModel = model.SavedModel(p);
            editJsonMode = model.SavedJsonMode(p);
            editEndpoint = model.SavedEndpoint(p);
            editKey = "";
            providerStatus = "";
        }

        private void DrawProviders()
        {
            if (catalogOpen) { DrawCatalog(); return; }
            GUILayout.Label("Provider settings", ui.Heading);
            GUILayout.Label("Active  ·  " + model.DisplayName, ui.Accent);
            string activeIssue = model.SetupIssue() ?? model.RetryMessage(model.Endpoint);
            if (activeIssue != null) GUILayout.Label(activeIssue, ui.Body);
            if (recentReplies.Count > 0)
            {
                if (GUILayout.Button(showReplies ? "Hide recent replies" : "Recent model replies", ui.Button))
                    showReplies = !showReplies;
                if (showReplies)
                    foreach (var reply in recentReplies) GUILayout.Label(reply, ui.Body);
            }
            GUILayout.Space(10);
            for (int i = 0; i < Provider.All.Length; i++)
            {
                if (i % 3 == 0) GUILayout.BeginHorizontal();
                var service = Provider.All[i];
                if (GUILayout.Button(service.Name, service == editing ? ui.Active : ui.Button,
                    GUILayout.Width((bounds.width - 54) / 3)) && service != editing)
                {
                    EditProvider(service);
                    GUI.FocusControl(null);
                    GUIUtility.ExitGUI();
                }
                if (i % 3 == 2 || i == Provider.All.Length - 1) GUILayout.EndHorizontal();
            }
            GUILayout.Space(10);
            GUILayout.BeginVertical(ui.Card);
            if (editing.Name != "Offline")
            {
                GUILayout.Label("Chat model ID", ui.Section);
                editModel = GUILayout.TextField(editModel, 180, ui.Field);
                if (editing.Name == "Custom")
                {
                    GUILayout.Label("Chat completions endpoint", ui.Section);
                    string endpoint = GUILayout.TextField(editEndpoint, 1024, ui.Field);
                    if (endpoint != editEndpoint) { editEndpoint = endpoint; editKey = ""; }
                }
                if (ModelClient.CatalogUrl(editing, editEndpoint) != null && GUILayout.Button("Browse models", ui.Button))
                {
                    BrowseModels();
                    GUI.FocusControl(null);
                    GUIUtility.ExitGUI();
                }
                if (editing.SupportsJsonOption)
                    editJsonMode = GUILayout.Toggle(editJsonMode, "  Request JSON replies");
                if (editing.KeyVariable != null)
                {
                    GUILayout.Label(editing.RequiresKey ? "Session key" : "Session key (optional)", ui.Section);
                    editKey = GUILayout.PasswordField(editKey, '*', 1024, ui.Field);
                    GUILayout.Space(5);
                    GUILayout.Label("Or set " + editing.KeyVariable + " before launching the game.", ui.Detail);
                }
            }
            else GUILayout.Label("Offline can found kingdoms, develop cities, and choose native creature decisions.", ui.Body);
            GUILayout.EndVertical();
        }

        private void DrawProviderActions()
        {
            Rule(6);
            if (catalogOpen)
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Back to provider", ui.Button))
                {
                    CloseCatalog();
                    tabScroll[(int)PanelTab.Providers] = Vector2.zero;
                    GUIUtility.ExitGUI();
                }
                if (catalogRequest == null && GUILayout.Button("Refresh list", ui.Button)) BrowseModels();
                GUILayout.EndHorizontal();
                return;
            }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Apply provider", ui.Primary)) ApplyProvider();
            if (model.Selected && GUILayout.Button("Test active provider", ui.Button)) StartProviderTest();
            GUILayout.EndHorizontal();
            if (!string.IsNullOrEmpty(providerStatus)) GUILayout.Label(providerStatus, ui.Accent);
        }

        private void ApplyProvider()
        {
            try
            {
                model.Select(editing, editModel, editEndpoint, editKey, editJsonMode);
                recentReplies.Clear();
                CancelRequest();
                CancelFoundingRequest();
                CancelEntityTurn();
                CloseLandscapeRequest();
                StopPilot();
                StopProviderTest();
                editKey = "";
                providerStatus = model.SetupIssue() ?? "Provider applied.";
                status = "Active provider updated.";
            }
            catch (ArgumentException e) { providerStatus = e.Message; }
            catch (Exception e) { providerStatus = "Could not save provider settings (" + e.GetType().Name + ")."; }
        }

        private void StartProviderTest()
        {
            var issue = model.SetupIssue();
            if (issue != null) providerStatus = issue;
            else if (model.Waiting) providerStatus = "Test deferred. Try again after the provider retry time.";
            else if (request != null || foundingRequest != null || entityRequest != null || landscapeRequest != null || providerTest != null) providerStatus = "An AI request is already in progress.";
            else
            {
                try
                {
                    string payload = model.ChatPayload(
                        "You are BoxAI, a WorldBox player. Inspect the marked tile. Return only a JSON object with action set to inspect_area and integer x and y.",
                        "{\"mapWidth\":32,\"mapHeight\":32,\"markedTile\":{\"x\":12,\"y\":8}}");
                    providerTest = model.SendChat(payload);
                    providerStatus = "Waiting for a sample map action…";
                }
                catch (Exception e) { providerStatus = "Could not start test (" + e.GetType().Name + ")."; }
            }
        }

        private void PollProviderTest()
        {
            if (providerTest == null || !providerTest.isDone) return;
            try
            {
                if (providerTest.result != UnityWebRequest.Result.Success)
                    providerStatus = ModelReply.HttpFailure(providerTest.responseCode);
                else
                {
                    var sample = ModelReply.Read(providerTest.downloadHandler.text);
                    if ((string)sample["action"] != "inspect_area" || Integer(sample, "x") != 12 || Integer(sample, "y") != 8)
                        throw new FormatException();
                    providerStatus = "Connection verified. The model selected the marked tile.";
                }
            }
            catch (ReplyError e) { providerStatus = e.Message; }
            catch (Exception) { providerStatus = "Expected inspect_area with x = 12 and y = 8."; }
            finally { RememberReply("Provider test", providerStatus); StopProviderTest(); }
        }

        private void StopProviderTest()
        {
            model.CloseRequest(providerTest);
            providerTest = null;
        }
    }
}
