using System;
using System.Collections.Generic;

namespace MyDesktopMaskot.Core
{
    /// <summary>言語・重み・クールダウンからセリフを選びます。キャラクターごとに所有します。</summary>
    public sealed class DialogueCatalog
    {
        private readonly List<DialogueEntry> entries = new List<DialogueEntry>();
        private readonly Dictionary<string, double> lastSelected = new Dictionary<string, double>(StringComparer.Ordinal);
        private readonly IClock clock;
        private readonly IRandomSource random;

        /// <summary>外部定義をコピーして選択器を作成します。空のカタログは選択結果なしとして扱います。</summary>
        /// <exception cref="ArgumentException">識別子重複、必須項目欠落、無効な数値がある場合です。</exception>
        public DialogueCatalog(IEnumerable<DialogueEntry> source, IClock clock, IRandomSource random)
        {
            this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
            this.random = random ?? throw new ArgumentNullException(nameof(random));
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (DialogueEntry item in source ?? Array.Empty<DialogueEntry>())
            {
                if (item == null || string.IsNullOrWhiteSpace(item.id) || string.IsNullOrWhiteSpace(item.pool))
                    throw new ArgumentException("セリフには識別子と候補群が必要です。", nameof(source));
                if (!ids.Add(item.id)) throw new ArgumentException("セリフ識別子が重複しています: " + item.id, nameof(source));
                SelectionRules.RequireNonNegative(item.weight, item.id + ".weight");
                SelectionRules.RequireNonNegative(item.cooldownSeconds, item.id + ".cooldownSeconds");
                entries.Add(new DialogueEntry
                {
                    id = item.id, pool = item.pool, text = item.text, locale = item.locale,
                    emotion = item.emotion, action = item.action, voice = item.voice,
                    audio = item.audio?.Copy(), attachmentId = item.attachmentId,
                    weight = item.weight, cooldownSeconds = item.cooldownSeconds
                });
            }
        }

        /// <summary>言語一致、キャラクター既定言語、言語未指定の順で選びます。候補なしはfalseです。</summary>
        public bool TrySelect(string pool, string locale, out DialogueEntry selected, string fallbackLocale = null)
        {
            selected = null;
            if (string.IsNullOrEmpty(pool)) return false;
            var exact = new List<DialogueEntry>();
            var neutral = new List<DialogueEntry>();
            var fallback = new List<DialogueEntry>();
            foreach (DialogueEntry item in entries)
            {
                if (item.pool != pool || item.weight <= 0 ||
                    (lastSelected.TryGetValue(item.id, out double time) && clock.Now - time < item.cooldownSeconds)) continue;
                if (string.Equals(item.locale ?? string.Empty, locale ?? string.Empty, StringComparison.OrdinalIgnoreCase)) exact.Add(item);
                else if (!string.IsNullOrEmpty(fallbackLocale) && string.Equals(item.locale, fallbackLocale, StringComparison.OrdinalIgnoreCase)) fallback.Add(item);
                else if (string.IsNullOrEmpty(item.locale)) neutral.Add(item);
            }
            List<DialogueEntry> candidates = exact.Count > 0 ? exact : fallback.Count > 0 ? fallback : neutral;
            if (candidates.Count == 0) return false;
            DialogueEntry chosen = SelectionRules.Choose(candidates, entry => entry.weight, random);
            lastSelected[chosen.id] = clock.Now;
            selected = new DialogueEntry
            {
                id = chosen.id, pool = chosen.pool, text = chosen.text, locale = chosen.locale,
                emotion = chosen.emotion, action = chosen.action, voice = chosen.voice,
                audio = chosen.audio?.Copy(), attachmentId = chosen.attachmentId,
                weight = chosen.weight, cooldownSeconds = chosen.cooldownSeconds
            };
            return true;
        }
    }

    internal static class SelectionRules
    {
        internal static void RequireNonNegative(float value, string name)
        {
            if (float.IsNaN(value) || float.IsInfinity(value) || value < 0)
                throw new ArgumentException("有限の非負数が必要です: " + name);
        }

        internal static T Choose<T>(IReadOnlyList<T> candidates, Func<T, float> weight, IRandomSource random)
        {
            double total = 0;
            for (int i = 0; i < candidates.Count; i++) total += weight(candidates[i]);
            double roll = random.NextDouble();
            if (double.IsNaN(roll) || roll < 0 || roll >= 1)
                throw new InvalidOperationException("乱数源は0以上1未満の有限値を返す必要があります。");
            double target = roll * total;
            for (int i = 0; i < candidates.Count; i++)
            {
                target -= weight(candidates[i]);
                if (target < 0) return candidates[i];
            }
            return candidates[candidates.Count - 1];
        }
    }
}
