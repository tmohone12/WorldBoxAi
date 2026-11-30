using System;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BoxAI
{
    internal sealed class ReplyError : FormatException
    {
        internal ReplyError(string message) : base(message) { }
    }

    internal static class ModelReply
    {
        private static readonly JsonLoadSettings UniqueKeys = new JsonLoadSettings {
            DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error };

        internal static JObject Object(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) throw new ReplyError("The model sent no final answer.");
            text = text.Trim();
            // Some chat templates put a prose preamble before the reasoning block.
            // Only the text after its closing tag may supply the action.
            while (true)
            {
                int tag = text.IndexOf("<think>", StringComparison.OrdinalIgnoreCase);
                int brace = text.IndexOf('{');
                if (tag < 0 || (brace >= 0 && brace < tag)) break;
                int end = text.IndexOf("</think>", tag + 7, StringComparison.OrdinalIgnoreCase);
                if (end < 0) throw new ReplyError("The reply ended during reasoning.");
                text = text.Substring(end + 8).TrimStart();
            }
            int first = text.IndexOf('{'), last = text.LastIndexOf('}');
            if (first < 0) throw new ReplyError("The model sent prose without a JSON action.");
            if (last < first || text.IndexOf('{',last+1) >= 0) throw new ReplyError("The JSON action was cut short.");
            if (text.StartsWith("[", StringComparison.Ordinal) || text.EndsWith("]", StringComparison.Ordinal))
                throw new ReplyError("The model must choose one action per turn.");
            try { return JObject.Parse(text.Substring(first, last - first + 1), UniqueKeys); }
            catch (JsonException) { throw new ReplyError("Expected one complete JSON object with unique fields."); }
        }

        internal static JObject Read(string response)
        {
            try { return ReadEnvelope(response); }
            catch (ReplyError) { throw; }
            catch (Exception e) when (e is InvalidCastException || e is ArgumentException || e is InvalidOperationException || e is FormatException)
            { throw new ReplyError("The provider returned an unexpected field type."); }
        }

        internal static string HttpFailure(long code)
        {
            string hint;
            switch (code)
            {
                case 0: return "Could not reach the provider. Check the endpoint, network, and local server.";
                case 400: case 422: hint = "Check the model ID and whether it accepts the selected reply format."; break;
                case 401: hint = "Check the session key or provider environment variable."; break;
                case 402: hint = "Check the provider account balance or plan."; break;
                case 403: hint = "Check the key's permissions and model access."; break;
                case 404: hint = "Check the endpoint and exact model ID."; break;
                case 413: hint = "The provider rejected the size of this request."; break;
                case 429: hint = "The provider limit was reached. Check quota or try again later."; break;
                default: hint = code >= 500 ? "The provider is temporarily unavailable." : "Check the selected service and endpoint."; break;
            }
            return "HTTP " + code + " · " + hint;
        }

        private static JObject Function(JObject call, string inputField)
        {
            if (call?["name"]?.Type != JTokenType.String || string.IsNullOrWhiteSpace((string)call["name"]))
                throw new ReplyError("The function call needs an action name.");
            var input = call[inputField];
            JObject args = input is JObject obj ? (JObject)obj.DeepClone() :
                input?.Type == JTokenType.String ? Object((string)input) : null;
            if (args == null) throw new ReplyError("The function call needs a JSON argument object.");
            if (args["action"] != null) throw new ReplyError("Conflicting function and action fields.");
            args["action"] = (string)call["name"];
            return args;
        }

        private static JObject ReadEnvelope(string response)
        {
            JObject envelope;
            try { envelope = JObject.Parse(response, UniqueKeys); }
            catch (JsonException) { throw new ReplyError("The provider returned an invalid response envelope."); }
            if (envelope["error"] != null && envelope["error"].Type != JTokenType.Null)
                throw new ReplyError("The provider reported an error in its response. Check the active model and account.");
            var choices = envelope["choices"] as JArray;
            if (choices?.Count > 1) throw new ReplyError("The provider returned more than one choice.");
            var choice = choices?.First as JObject;
            var message = (choice?["message"] ?? envelope["message"]) as JObject;
            string finish = (string)(choice?["finish_reason"] ?? envelope["stop_reason"] ?? envelope["done_reason"]);
            if (finish == "model_context_window_exceeded") throw new ReplyError("The model reached its context window limit.");
            if (finish == "length" || finish == "max_tokens")
                throw new ReplyError("The provider cut off the answer at its output limit.");
            if (finish == "content_filter" || finish == "refusal" || !string.IsNullOrWhiteSpace((string)message?["refusal"]))
                throw new ReplyError("The provider declined this turn.");

            JToken content = message?["content"] ?? envelope["content"] ?? choice?["text"];
            var blocks = content as JArray;
            string answer = blocks == null ? (content?.Type == JTokenType.String ? (string)content : null) :
                string.Concat(blocks.OfType<JObject>().Where(b => (string)b["type"] == "text" || (string)b["type"] == "output_text")
                    .Select(b => (string)b["text"]));
            var nativeCalls = blocks?.OfType<JObject>().Where(b => (string)b["type"] == "tool_use").ToArray() ?? Array.Empty<JObject>();
            var calls = message?["tool_calls"] as JArray;
            var legacyCall = message?["function_call"] as JObject;
            int callCount = (calls?.Count ?? 0) + nativeCalls.Length + (legacyCall == null ? 0 : 1);
            if (callCount > 1 || (callCount == 1 && (content is JObject || answer?.Contains("{") == true)))
                throw new ReplyError("The model proposed more than one instruction. Choose one action per turn.");

            JObject result;
            if (nativeCalls.Length == 1) result = Function(nativeCalls[0], "input");
            else if (callCount == 1) result = Function(legacyCall ?? (calls?[0] as JObject)?["function"] as JObject, "arguments");
            else if (content is JObject direct) result = direct;
            else
            {
                if (string.IsNullOrWhiteSpace(answer) && (message?["reasoning_content"]?.Type == JTokenType.String ||
                    message?["reasoning"]?.Type == JTokenType.String || message?["thinking"]?.Type == JTokenType.String ||
                    blocks?.Any(b => (string)b["type"] == "thinking") == true))
                    throw new ReplyError("The model returned reasoning without a final action. Try JSON replies or a different chat model.");
                result = Object(answer);
            }

            var argumentFields = new[] { "arguments", "parameters", "args" }.Where(k => result[k] != null).ToArray();
            if (argumentFields.Length > 1) throw new ReplyError("The action included two argument lists.");
            if (result["action"] == null && result["name"]?.Type == JTokenType.String && argumentFields.Length == 1)
                return Function(result, argumentFields[0]);
            if (result["action"]?.Type == JTokenType.String && argumentFields.Length == 1)
            {
                var input = result[argumentFields[0]];
                var arguments = input is JObject obj ? obj : input.Type == JTokenType.String ? Object((string)input) : null;
                if (arguments == null) throw new ReplyError("The action arguments must be a JSON object.");
                foreach (var p in arguments.Properties())
                {
                    if (result[p.Name] != null) throw new ReplyError("The action repeats an argument.");
                    result[p.Name] = p.Value.DeepClone();
                }
                result.Remove(argumentFields[0]);
            }
            return result;
        }
    }
}
