using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine.Networking;

namespace BoxAI
{
    internal sealed class ProviderRetry
    {
        private int failures;
        internal DateTimeOffset Until { get; private set; }

        internal void Delay(string header, DateTimeOffset now)
        {
            if (Until <= now) failures = Math.Min(failures + 1, 4);
            DateTimeOffset next;
            if (long.TryParse(header?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long seconds))
                next = seconds >= (DateTimeOffset.MaxValue - now).TotalSeconds ? DateTimeOffset.MaxValue : now.AddSeconds(seconds);
            else if (!DateTimeOffset.TryParseExact(header?.Trim(), "r", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out next))
                next = now.AddSeconds(15 * (1 << (Math.Max(1, failures) - 1)));
            if (next > Until) Until = next;
        }
    }

    internal sealed partial class ModelClient
    {
        private readonly Dictionary<string, ProviderRetry> delays = new Dictionary<string, ProviderRetry>();
        private readonly List<KeyValuePair<UnityWebRequest, string>> inFlight = new List<KeyValuePair<UnityWebRequest, string>>();

        internal bool Waiting => RetryPending(Endpoint);
        private bool RetryPending(string endpoint) => endpoint != null && delays.TryGetValue(endpoint, out var delay) &&
            delay.Until > DateTimeOffset.UtcNow;

        internal string RetryMessage(string endpoint)
        {
            if (endpoint == null || !delays.TryGetValue(endpoint, out var delay)) return null;
            var remaining = delay.Until - DateTimeOffset.UtcNow;
            if (remaining <= TimeSpan.Zero) return null;
            string time = remaining.TotalMinutes < 1 ? Math.Ceiling(remaining.TotalSeconds) + "s" :
                remaining.TotalHours < 1 ? Math.Ceiling(remaining.TotalMinutes) + " min" :
                remaining.TotalDays < 1 ? Math.Ceiling(remaining.TotalHours) + " h" : Math.Ceiling(remaining.TotalDays) + " days";
            return "Provider retry in " + time + ".";
        }

        private UnityWebRequest Send(UnityWebRequest request, string endpoint)
        {
            try
            {
                var wait = RetryMessage(endpoint);
                if (wait != null) throw new InvalidOperationException(wait);
                request.SendWebRequest();
                inFlight.Add(new KeyValuePair<UnityWebRequest, string>(request, endpoint));
                return request;
            }
            catch { request.Dispose(); throw; }
        }

        internal void PollResponses()
        {
            for (int i = inFlight.Count - 1; i >= 0; i--)
            {
                var entry = inFlight[i];
                var request = entry.Key;
                if (!request.isDone) continue;
                inFlight.RemoveAt(i);
                var now = DateTimeOffset.UtcNow;
                if (request.responseCode == 429 || request.responseCode == 503)
                {
                    if (!delays.TryGetValue(entry.Value, out var delay)) delays[entry.Value] = delay = new ProviderRetry();
                    delay.Delay(request.GetResponseHeader("Retry-After"), now);
                }
                else if (request.result == UnityWebRequest.Result.Success && !RetryPending(entry.Value))
                    delays.Remove(entry.Value);
            }
        }

        internal void CloseRequest(UnityWebRequest request)
        {
            if (request == null) return;
            PollResponses();
            inFlight.RemoveAll(entry => ReferenceEquals(entry.Key, request));
            if (!request.isDone) request.Abort();
            request.Dispose();
        }
    }
}
