using System;
using System.Collections.Generic;

namespace MyDesktopMaskot.Core
{
    /// <summary>イベントとクールダウンから候補を絞り、優先度と重みで意味定義を選択します。</summary>
    internal sealed class ReactionResolver
    {
        private readonly List<ReactionDefinition> definitions = new List<ReactionDefinition>();
        private readonly Dictionary<string, ReactionDefinition> byId = new Dictionary<string, ReactionDefinition>(StringComparer.Ordinal);
        private readonly Dictionary<string, double> started = new Dictionary<string, double>(StringComparer.Ordinal);
        private readonly IClock clock;
        private readonly IRandomSource random;

        internal ReactionResolver(IEnumerable<ReactionDefinition> source, IClock clock, IRandomSource random)
        {
            this.clock = clock;
            this.random = random;
            foreach (ReactionDefinition item in source ?? Array.Empty<ReactionDefinition>())
            {
                if (item == null || string.IsNullOrWhiteSpace(item.id) || string.IsNullOrWhiteSpace(item.eventId))
                    throw new ArgumentException("リアクションには識別子とイベントが必要です。", nameof(source));
                if (byId.ContainsKey(item.id)) throw new ArgumentException("リアクション識別子が重複しています: " + item.id, nameof(source));
                SelectionRules.RequireNonNegative(item.weight, item.id + ".weight");
                SelectionRules.RequireNonNegative(item.cooldownSeconds, item.id + ".cooldownSeconds");
                SelectionRules.RequireNonNegative(item.durationSeconds, item.id + ".durationSeconds");
                var copy = new ReactionDefinition
                {
                    id = item.id, eventId = item.eventId, action = item.action, expression = item.expression,
                    effect = item.effect, dialoguePool = item.dialoguePool, voice = item.voice,
                    audio = item.audio?.Copy(), attachmentId = item.attachmentId, resumePolicy = item.resumePolicy,
                    presentation = item.presentation, variant = item.variant, returnAction = item.returnAction,
                    followUp = item.followUp, priority = item.priority, cooldownSeconds = item.cooldownSeconds,
                    durationSeconds = item.durationSeconds, weight = item.weight, interruptible = item.interruptible,
                    tags = item.tags == null ? Array.Empty<string>() : (string[])item.tags.Clone()
                };
                definitions.Add(copy);
                byId.Add(copy.id, copy);
            }
            ValidateFollowUps();
        }

        internal bool TryResolve(string eventId, out ReactionDefinition selected)
        {
            var candidates = new List<ReactionDefinition>();
            int priority = int.MinValue;
            foreach (ReactionDefinition item in definitions)
            {
                if (item.eventId != eventId || !IsAvailable(item) || item.priority < priority) continue;
                if (item.priority > priority)
                {
                    candidates.Clear();
                    priority = item.priority;
                }
                candidates.Add(item);
            }
            selected = candidates.Count == 0 ? null : SelectionRules.Choose(candidates, entry => entry.weight, random);
            return selected != null;
        }

        internal bool TryFollowUp(string id, out ReactionDefinition definition)
        {
            definition = null;
            return !string.IsNullOrEmpty(id) && byId.TryGetValue(id, out definition) && IsAvailable(definition);
        }

        internal bool IsAvailable(ReactionDefinition definition) => definition.weight > 0 &&
            (!started.TryGetValue(definition.id, out double time) || clock.Now - time >= definition.cooldownSeconds);

        internal void MarkStarted(ReactionDefinition definition) => started[definition.id] = clock.Now;

        private void ValidateFollowUps()
        {
            foreach (ReactionDefinition origin in definitions)
            {
                var path = new HashSet<string>(StringComparer.Ordinal) { origin.id };
                ReactionDefinition cursor = origin;
                while (!string.IsNullOrEmpty(cursor.followUp))
                {
                    if (!byId.TryGetValue(cursor.followUp, out ReactionDefinition next))
                        throw new ArgumentException("後続リアクションが存在しません: " + cursor.followUp);
                    if (!path.Add(next.id)) throw new ArgumentException("後続リアクションが循環しています: " + origin.id);
                    cursor = next;
                }
            }
        }
    }
}
