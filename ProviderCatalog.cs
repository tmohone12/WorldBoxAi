using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace BoxAI
{
    internal sealed partial class ModelClient
    {
        internal static string CatalogUrl(Provider provider, string endpoint, string after = null)
        {
            if (provider.Name == "Ollama") return "http://127.0.0.1:11434/api/tags";
            if (provider.Name == "Anthropic") return "https://api.anthropic.com/v1/models?limit=1000" +
                (after == null ? "" : "&after_id=" + Uri.EscapeDataString(after));
            endpoint = (provider.Url ?? endpoint)?.Trim();
            const string suffix = "/chat/completions";
            if (provider.Name == "Offline" || !ValidEndpoint(endpoint)) return null;
            var uri = new Uri(endpoint);
            string path = uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
            if (uri.Query.Length != 0 || uri.Fragment.Length != 0 || !path.EndsWith(suffix, StringComparison.Ordinal)) return null;
            return path.Substring(0, path.Length - suffix.Length) + "/models";
        }

        internal UnityWebRequest FetchModels(Provider provider, string endpoint, string draftKey, string after)
        {
            endpoint = (provider.Url ?? endpoint)?.Trim();
            var url = CatalogUrl(provider, endpoint, after);
            if (url == null) throw new InvalidOperationException("Enter a model ID for this endpoint.");
            bool publicList = provider.Name == "NanoGPT" || provider.Name == "OpenRouter" || provider.Name == "Ollama";
            string key = null;
            if (!publicList)
            {
                key = string.IsNullOrWhiteSpace(draftKey) ? (provider == Active && endpoint == Endpoint ? Key :
                    Environment.GetEnvironmentVariable(provider.KeyVariable)) : draftKey.Trim();
                if (provider.RequiresKey && string.IsNullOrWhiteSpace(key))
                    throw new InvalidOperationException("Enter a session key or set " + provider.KeyVariable + " to browse models.");
            }
            var req = UnityWebRequest.Get(url);
            try
            {
                req.timeout = 20;
                req.redirectLimit = 0;
                SetProviderHeaders(req, provider, key);
            }
            catch { req.Dispose(); throw; }
            return Send(req, endpoint);
        }

        internal static string[] ReadModelList(string json, bool ollama, out string after)
        {
            after = null;
            var payload = JObject.Parse(json);
            if (!(payload[ollama ? "models" : "data"] is JArray rows))
                throw new FormatException("The provider returned an unreadable model list.");
            if (payload["has_more"]?.Type == JTokenType.Boolean && (bool)payload["has_more"])
            {
                after = payload["last_id"]?.Type == JTokenType.String ? (string)payload["last_id"] : null;
                if (string.IsNullOrWhiteSpace(after)) throw new FormatException("The provider omitted its next-page cursor.");
            }
            return rows.OfType<JObject>().Select(row => row[ollama ? "name" : "id"])
                .Where(id => id?.Type == JTokenType.String).Select(id => (string)id)
                .Where(id => !string.IsNullOrWhiteSpace(id) && id.Length <= 180 && !id.Any(char.IsControl))
                .Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.OrdinalIgnoreCase).ToArray();
        }
    }

    public sealed partial class WorldBoxMod
    {
        private const int ModelPageSize = 8;
        private UnityWebRequest catalogRequest;
        private bool catalogOpen;
        private string catalogQuery = "", catalogStatus = "", catalogAfter, requestedAfter;
        private readonly SortedSet<string> catalogIds = new SortedSet<string>(StringComparer.Ordinal);
        private string[] matchingModels = Array.Empty<string>();
        private int catalogPage;

        private void CloseCatalog()
        {
            model.CloseRequest(catalogRequest);
            catalogRequest = null;
            catalogOpen = false;
            catalogIds.Clear();
            matchingModels = Array.Empty<string>();
            catalogAfter = requestedAfter = null;
            catalogQuery = catalogStatus = "";
            catalogPage = 0;
        }

        private void BrowseModels(bool more = false)
        {
            if (catalogRequest != null || (more && catalogAfter == null)) return;
            requestedAfter = more ? catalogAfter : null;
            catalogOpen = true;
            tabScroll[(int)PanelTab.Providers] = Vector2.zero;
            if (model.RetryMessage(editing.Url ?? editEndpoint) != null)
            {
                catalogStatus = "Refresh the list when the provider is available.";
                return;
            }
            try
            {
                catalogRequest = model.FetchModels(editing, editEndpoint, editKey, requestedAfter);
                catalogStatus = "Loading models…";
            }
            catch (InvalidOperationException e) { catalogStatus = e.Message; }
            catch (Exception) { catalogStatus = "Could not start the model list request."; }
        }

        private void FilterModels(string query)
        {
            catalogQuery = query;
            matchingModels = catalogIds.Where(id => id.IndexOf(query.Trim(), StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
            catalogPage = 0;
        }

        private void PollCatalog()
        {
            if (catalogRequest == null || !catalogRequest.isDone) return;
            try
            {
                if (catalogRequest.result != UnityWebRequest.Result.Success)
                { catalogStatus = ModelReply.HttpFailure(catalogRequest.responseCode); return; }
                var ids = ModelClient.ReadModelList(catalogRequest.downloadHandler.text, editing.Name == "Ollama", out var after);
                if (after != null && after == requestedAfter) throw new FormatException("The provider repeated its page cursor.");
                if (requestedAfter == null) catalogIds.Clear();
                catalogIds.UnionWith(ids);
                catalogAfter = editing.Name == "Anthropic" ? after : null;
                FilterModels(catalogQuery);
                catalogStatus = catalogIds.Count == 0 ? "The provider returned no models." : "";
            }
            catch (JsonException) { catalogStatus = "The provider returned an unreadable model list."; }
            catch (FormatException e) { catalogStatus = e.Message; }
            finally { model.CloseRequest(catalogRequest); catalogRequest = null; }
        }

        private void ChooseModel(string id)
        {
            if (!catalogIds.Contains(id)) return;
            editModel = id;
            CloseCatalog();
            providerStatus = "Model selected. Apply provider to use it.";
            tabScroll[(int)PanelTab.Providers] = Vector2.zero;
        }

        private void DrawCatalog()
        {
            GUILayout.Label(editing.Name + " models", ui.Heading);
            if (catalogStatus.Length != 0) GUILayout.Label(catalogStatus, ui.Body);
            var wait = model.RetryMessage(editing.Url ?? editEndpoint);
            if (wait != null) GUILayout.Label(wait, ui.Accent);
            if (catalogIds.Count > 0)
            {
                GUILayout.Label("Search models", ui.Section);
                string query = GUILayout.TextField(catalogQuery, 180, ui.Field);
                if (query != catalogQuery) FilterModels(query);
                int pages = (matchingModels.Length + ModelPageSize - 1) / ModelPageSize;
                string count = matchingModels.Length == 1 ? "1 model" : matchingModels.Length + " models";
                if (pages > 1) count += "  ·  Page " + (catalogPage + 1) + " of " + pages;
                GUILayout.Label(matchingModels.Length == 0 ? "No matching models" : count, ui.Detail);
                foreach (var id in matchingModels.Skip(catalogPage * ModelPageSize).Take(ModelPageSize))
                {
                    if (!GUILayout.Button(id, id == editModel ? ui.SelectedModelOption : ui.ModelOption)) continue;
                    ChooseModel(id);
                    GUI.FocusControl(null);
                    GUIUtility.ExitGUI();
                }
                if (pages > 1)
                {
                    GUILayout.BeginHorizontal();
                    if (catalogPage > 0 && GUILayout.Button("Previous", ui.Button)) catalogPage--;
                    if (catalogPage + 1 < pages && GUILayout.Button("Next", ui.Button)) catalogPage++;
                    GUILayout.EndHorizontal();
                }
            }
            if (catalogRequest == null && catalogAfter != null && GUILayout.Button("Load more models", ui.Button))
                BrowseModels(true);
        }
    }
}
