using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace BoxAI
{
    public sealed class Campaign
    {
        public long WarId, AttackerId, DefenderId;
        public int StartYear, Deaths;
        public int? EndYear;
        public bool WorldPlayerDeclaration;
        public string WarName, Attacker, Defender, Ruler, Reason, Outcome;
        public string PeaceRuler, PeaceReason, PeaceCouncil, DeclarationCouncil;

        public bool Between(long a, long b)
        {
            return (AttackerId == a && DefenderId == b) || (AttackerId == b && DefenderId == a);
        }

        public string Summary()
        {
            var end = EndYear.HasValue ? "Ended in " + EndYear + " (" + Outcome + ")" : Outcome ?? "Ongoing";
            var declaration = WorldPlayerDeclaration ? "The world player brought " + Attacker + " and " + Defender +
                " into war." : Ruler + " of " + Attacker + " declared war on " + Defender + ". " + Reason;
            return "Year " + StartYear + " | " + WarName + "\n" + declaration + "\n" + end +
                (EndYear.HasValue ? " | " + Deaths + " casualties" : "") +
                (PeaceRuler == null ? "" : "\n" + PeaceRuler + " signed peace. " + PeaceReason);
        }
    }

    public sealed class RealmMemory
    {
        public string PlayerInstructions = "";
        public int KingdomTarget = 1;
        public DecisionTiming Timing = new DecisionTiming();
        public bool AllowAgeChanges;
        public FoundingRun Founding;
        public LandscapeJob Landscape;
        public List<long> Kingdoms;
        public List<CreatureControl> Creatures = new List<CreatureControl>();
        public Dictionary<string, ControllerRecord> Controllers = new Dictionary<string, ControllerRecord>();
        // Earlier saves kept only the most recent result of each assignment.
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public Dictionary<string, string> ControllerNotes;
        public bool Enabled;
        public bool AllowPeace;
        public bool AllowWar = true;
        public int LastCouncilYear = -1;
        public long LastKingdom = -1;
        public List<Campaign> Campaigns = new List<Campaign>();
    }

    public sealed class Brief
    {
        public int Year, Strength, RivalStrength, Opinion;
        public string Kingdom, Rival, Ruler;
        public long KingdomId, RivalId, RulerId;
        public long WarId = -1;
        public string WarName;
        public int WarYears, Losses, RivalLosses;
        public string Action => WarId >= 0 ? "peace" : "declare";
        public List<Campaign> History;
        public CreatureMind RulerMind, RivalRulerMind;
        public object WorldContext;
        public string PlayerInstructions;
        public string StandingOrders;
        public string[] RecentTurns;
    }

    public sealed class Vote
    {
        public bool Declare, Peace;
        public string Reason;

        public static Vote Local(Brief b)
        {
            if (b.WarId >= 0)
            {
                if (b.WarYears >= 12 || b.Strength <= b.RivalStrength || b.Losses >= Math.Max(8, b.Strength / 2))
                    return new Vote { Peace = true, Reason = "Our people have given enough to this war. We will sign peace." };
                return new Vote { Reason = "The ruler believes this campaign can still achieve its aims." };
            }
            var prior = b.History.FirstOrDefault();
            if (prior != null && prior.EndYear.HasValue && b.Year - prior.EndYear.Value < 12)
                return new Vote { Reason = "The ruler wants time to recover from the last war." };
            bool grievance = prior != null && prior.AttackerId == b.RivalId;
            bool advantage = (long)b.Strength * 4 >= (long)b.RivalStrength * 5;
            bool lost = prior != null && (prior.AttackerId == b.KingdomId ? prior.Outcome == "Defenders" : prior.Outcome == "Attackers");
            if (lost && !advantage)
                return new Vote { Reason = "After losing the last war, the ruler wants a larger advantage." };
            if (grievance && b.Strength >= b.RivalStrength)
                return new Vote { Declare = true, Reason = "The ruler seeks retaliation for " + prior.WarName + "." };
            if (advantage || b.Opinion < -20)
                return new Vote { Declare = true, Reason = advantage
                    ? "The ruler believes a military advantage will decide the war."
                    : "Relations have deteriorated enough for the ruler to seek war." };
            return new Vote { Reason = "The ruler sees too little advantage in a new campaign." };
        }

        public static Vote FromContent(string content, string offeredAction)
        {
            if (string.IsNullOrWhiteSpace(content)) throw new FormatException();
            var json = JObject.Parse(content);
            var field = json["choice"] ?? json["action"];
            string choice = field?.Type == JTokenType.String ? (string)field : null;
            if (json["action"] != null && !JToken.DeepEquals(json["action"], field)) throw new FormatException();
            string reason = json["reason"]?.Type == JTokenType.String ? (string)json["reason"] : null;
            if ((choice != offeredAction && choice != "hold") || string.IsNullOrWhiteSpace(reason) || reason.Length > 240)
                throw new FormatException();
            return new Vote { Declare = choice == "declare", Peace = choice == "peace", Reason = string.Join(" ", reason.Split(
                new[] { '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries)).Trim() };
        }
    }
}
