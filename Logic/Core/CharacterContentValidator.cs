using System;
using System.Collections.Generic;

namespace MyDesktopMaskot.Core
{
    /// <summary>意味検査の診断です。描画資産参照は表示層で別途検査します。</summary>
    public sealed class ContentDiagnostic
    {
        /// <summary>Error、Warning、Infoの診断区分です。</summary>
        public string Severity { get; }
        /// <summary>表示や検証記録で参照する安定した診断コードです。</summary>
        public string Code { get; }
        /// <summary>対象IDや欠落理由を含む日本語の診断説明です。</summary>
        public string Message { get; }
        /// <summary>診断区分・コード・説明を固定します。</summary>
        public ContentDiagnostic(string severity, string code, string message) { Severity = severity; Code = code; Message = message; }
    }
    /// <summary>全個体で共通の意味ID、必須経路、添付三状態の検証を行います。</summary>
    public static class CharacterContentValidator
    {
        /// <summary>個体名に依存せず意味参照を検査し、診断を返します。描画資産の実在検査は行いません。</summary>
        public static IReadOnlyList<ContentDiagnostic> Validate(CharacterContent content, Func<string, AttachmentTemplate> resolveAttachment = null)
        {
            var issues = new List<ContentDiagnostic>();
            Action<string, string, string> add = (severity, code, message) => issues.Add(new ContentDiagnostic(severity, code, message));
            if (content == null) { add("Error", "content_missing", "キャラクター定義がありません。"); return issues; }
            if (content.schemaVersion < 0 || content.schemaVersion > 1) add("Error", "schema", "未対応のコンテンツ形式です。");
            if (string.IsNullOrWhiteSpace(content.characterId)) add("Error", "character_id", "個体IDがありません。");
            if (string.IsNullOrWhiteSpace(content.idleAction)) add("Error", "idle_missing", "必須の待機動作がありません。");
            try
            {
                var clock = new ValidationClock();
                _ = new ReactionResolver(content.reactions, clock, new SystemRandomSource(1));
                _ = new DialogueCatalog(content.dialogues, clock, new SystemRandomSource(1));
                SelectionRules.RequireNonNegative(content.minSpeechSeconds, "minSpeechSeconds");
                SelectionRules.RequireNonNegative(content.secondsPerCharacter, "secondsPerCharacter");
            }
            catch (ArgumentException exception) { add("Error", "definition_invalid", exception.Message); }
            var events = new HashSet<string>(StringComparer.Ordinal);
            var pools = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in content.dialogues ?? Array.Empty<DialogueEntry>())
            {
                if (entry == null) continue;
                pools.Add(entry.pool ?? "");
                ValidateAsset(entry.audio, "dialogue " + entry.id, add);
                ValidateReference(entry.attachmentId, resolveAttachment, add);
            }
            foreach (var reaction in content.reactions ?? Array.Empty<ReactionDefinition>())
            {
                if (reaction == null) continue;
                events.Add(reaction.eventId ?? "");
                if (!string.IsNullOrEmpty(reaction.dialoguePool) && !pools.Contains(reaction.dialoguePool)) add("Error", "pool_missing", reaction.dialoguePool);
                if (!string.IsNullOrEmpty(reaction.resumePolicy) && reaction.resumePolicy != "Replay" && reaction.resumePolicy != "Discard") add("Error", "resume_policy", reaction.id + ": Replay/Discardが必要です。");
                ValidateAsset(reaction.audio, "reaction " + reaction.id, add);
                ValidateReference(reaction.attachmentId, resolveAttachment, add);
            }
            foreach (var required in new[] { "lifecycle.startup", "lifecycle.shutdown", "capability.started", "capability.completed", "capability.failed", "greeting.completed", "greeting.failed" })
                if (!events.Contains(required)) add("Error", "event_missing", "必須イベント: " + required);
            foreach (var required in content.showcaseEvents ?? Array.Empty<string>())
                if (required == null || !events.Contains(required)) add("Error", "showcase_missing", "紹介イベント: " + required);
            return issues;
        }
        private static void ValidateReference(string id, Func<string, AttachmentTemplate> resolve, Action<string,string,string> add)
        {
            if (string.IsNullOrEmpty(id)) return;
            var template = resolve?.Invoke(id);
            if (template == null) { add("Warning", "attachment_missing", "添付を省略します: " + id); return; }
            ValidateAsset(template.image, id + ".image", add);
            ValidateAsset(template.audio, id + ".audio", add);
            var table = template.table;
            if (table == null) return;
            if (!ValidState(table.state)) add("Error", "attachment_state", id + ".table.state");
            if (table.state == "value" && table.value == null) add("Error", "table_missing", id + ".table.value");
            foreach (var column in table.value?.columns ?? Array.Empty<TableColumn>())
                if (column == null || float.IsNaN(column.width) || float.IsInfinity(column.width) || column.width <= 0 ||
                    (column.kind != "Text" && column.kind != "Number")) add("Error", "table_column", id + ": 列の幅・種別が不正です。");
        }
        private static void ValidateAsset(AssetAttachment value, string path, Action<string,string,string> add)
        {
            if (value == null) return;
            if (!ValidState(value.state)) add("Error", "attachment_state", path);
            if (value.state == "value" && string.IsNullOrWhiteSpace(value.value)) add("Error", "attachment_value", path);
        }
        private static bool ValidState(string value) => string.IsNullOrEmpty(value) || value == "inherit" || value == "clear" || value == "value";
        private sealed class ValidationClock : IClock { public double Now => 0; }
    }
}
