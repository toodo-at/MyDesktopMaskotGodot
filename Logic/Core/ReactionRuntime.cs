using System;
using System.Collections.Generic;

namespace MyDesktopMaskot.Core
{
    /// <summary>所有スレッド上で有限キュー、再提示、二段階終了を調停します。</summary>
    public sealed class ReactionRuntime : IDisposable
    {
        private sealed class Pending
        {
            internal ReactionDefinition Definition;
            internal string Text;
            internal PresentationPayload Payload;
            internal PresentationRequest Selected;
            internal double Consumed;
            internal long Sequence;
        }
        private sealed class Playback
        {
            internal Pending Pending;
            internal IPresentationHandle Handle;
            internal double Started;
            internal double Minimum;
            internal double Limit;
            internal bool FinishRequested;
            internal bool Shutdown;
        }
        private readonly ICharacterPresentation presentation;
        private readonly IClock clock;
        private readonly ReactionResolver resolver;
        private readonly DialogueCatalog dialogues;
        private readonly Func<string, AttachmentTemplate> resolveAttachment;
        private readonly Action<string> report;
        private readonly List<Pending> queue = new List<Pending>();
        private readonly int queueCapacity;
        private readonly bool waitForScrolling;
        private readonly string idleAction;
        private string locale;
        private readonly string fallbackLocale;
        private readonly float minSpeechSeconds, secondsPerCharacter;
        private double maxWaitSeconds, shutdownMaxWaitSeconds;
        private Playback active;
        private long sequence;
        private bool disposed;
        /// <summary>現在の提示または容量内の待機要求が存在するかどうかです。</summary>
        public bool IsBusy => !disposed && (active != null || queue.Count > 0);
        /// <summary>通常待機・Replay・followUpを合算した現在の待機件数です。</summary>
        public int WaitingCount => queue.Count;
        /// <summary>直近の受付拒否理由です。</summary>
        public string LastRejection { get; private set; } = "";

        /// <summary>個体ごとの定義を複製し、表示先・時計・選択器・添付解決器を接続します。</summary>
        public ReactionRuntime(CharacterContent content, ICharacterPresentation presentation, IClock clock,
            IRandomSource random, int queueCapacity = 16, double maxWaitSeconds = 300,
            double shutdownMaxWaitSeconds = 5, Func<string, AttachmentTemplate> resolveAttachment = null, Action<string> report = null, bool waitForScrolling = false)
        {
            if (content == null) throw new ArgumentNullException(nameof(content));
            if (random == null) throw new ArgumentNullException(nameof(random));
            if (queueCapacity < 0) throw new ArgumentOutOfRangeException(nameof(queueCapacity));
            this.presentation = presentation ?? throw new ArgumentNullException(nameof(presentation));
            this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
            this.queueCapacity = queueCapacity;
            this.waitForScrolling = waitForScrolling;
            this.resolveAttachment = resolveAttachment;
            this.report = report;
            SetWaitLimits(maxWaitSeconds, shutdownMaxWaitSeconds);
            idleAction = content.idleAction ?? "";
            locale = fallbackLocale = content.locale;
            SelectionRules.RequireNonNegative(content.minSpeechSeconds, nameof(content.minSpeechSeconds));
            SelectionRules.RequireNonNegative(content.secondsPerCharacter, nameof(content.secondsPerCharacter));
            minSpeechSeconds = content.minSpeechSeconds;
            secondsPerCharacter = content.secondsPerCharacter;
            resolver = new ReactionResolver(content.reactions, clock, random);
            dialogues = new DialogueCatalog(content.dialogues, clock, random);
        }
        /// <summary>次に開始する提示の待機上限を変更します。</summary>
        public void SetWaitLimits(double maximum, double shutdownMaximum)
        {
            if (double.IsNaN(maximum) || double.IsInfinity(maximum) || maximum <= 0 ||
                double.IsNaN(shutdownMaximum) || double.IsInfinity(shutdownMaximum) || shutdownMaximum <= 0)
                throw new ArgumentOutOfRangeException(nameof(maximum));
            maxWaitSeconds = maximum; shutdownMaxWaitSeconds = shutdownMaximum;
        }
        /// <summary>受付後だけセリフを選択します。容量0でも空き状態への即時提示ができます。</summary>
        public bool Publish(string eventId, string textOverride = null, PresentationPayload payload = null)
        {
            ThrowIfDisposed();
            if (string.IsNullOrWhiteSpace(eventId) || ContainsEvent(eventId)) return Reject("duplicate_or_empty");
            if (!resolver.TryResolve(eventId, out var definition)) return Reject("undefined_or_cooldown");
            var pending = new Pending { Definition = definition, Text = textOverride, Payload = payload?.Copy(), Sequence = ++sequence };
            if (active == null) { Start(pending); return true; }
            if (active.Pending.Definition.interruptible && definition.priority > active.Pending.Definition.priority)
            {
                var old = active;
                old.Pending.Consumed += Math.Max(0, clock.Now - old.Started);
                old.Handle.Cancel(PresentationStatus.Cancelled);
                active = null;
                if (!string.Equals(old.Pending.Definition.resumePolicy, "Discard", StringComparison.OrdinalIgnoreCase))
                {
                    if (!Enqueue(old.Pending)) Report("Replay破棄: 容量超過 " + old.Pending.Definition.id);
                }
                Start(pending);
                return true;
            }
            return Enqueue(pending);
        }
        /// <summary>通常キューを取消し、容量に関係なく終了演出を開始します。</summary>
        public bool BeginShutdown()
        {
            ThrowIfDisposed();
            CancelAll();
            if (!resolver.TryResolve("lifecycle.shutdown", out var definition)) return false;
            Start(new Pending { Definition = definition, Sequence = ++sequence }, true);
            return true;
        }
        /// <summary>有限内容完了→出側要求→最終完了を進めます。時間は単調・unscaled時計です。</summary>
        public void Tick()
        {
            ThrowIfDisposed();
            if (active == null) return;
            var current = active;
            double elapsed = Math.Max(0, clock.Now - current.Started);
            if (current.Pending.Consumed + elapsed >= current.Limit)
            {
                current.Handle.Cancel(PresentationStatus.TimedOut);
                Report("提示期限超過: " + current.Pending.Definition.id);
                Complete(false);
                return;
            }
            var status = current.Handle.Status;
            if (status == PresentationStatus.Cancelled || status == PresentationStatus.Failed || status == PresentationStatus.TimedOut)
            { Complete(false); return; }
            if (!current.FinishRequested && elapsed >= current.Minimum && current.Handle.IsContentComplete)
            {
                current.FinishRequested = true;
                current.Handle.RequestFinish();
            }
            if (current.FinishRequested && current.Handle.Status == PresentationStatus.Completed) Complete(true);
        }
        /// <summary>以後に選択するセリフの言語を変更します。確定済みの提示内容は保持します。</summary>
        public void SetLocale(string value) { ThrowIfDisposed(); locale = value ?? ""; }
        /// <summary>現在のハンドルを取消し、全待機要求を破棄します。Cooldown履歴は保持します。</summary>
        public void CancelAll()
        {
            ThrowIfDisposed();
            active?.Handle.Cancel(PresentationStatus.Cancelled);
            active = null; queue.Clear(); presentation.Clear();
        }
        /// <summary>現在の提示と待機キューを冪等に解放します。</summary>
        public void Dispose()
        {
            if (disposed) return;
            try { CancelAll(); } finally { disposed = true; }
        }
        private bool Enqueue(Pending pending)
        {
            if (queueCapacity == 0) return Reject("no_buffer");
            if (queue.Count >= queueCapacity)
            {
                int worst = 0;
                for (int i = 1; i < queue.Count; i++)
                    if (queue[i].Definition.priority < queue[worst].Definition.priority ||
                        (queue[i].Definition.priority == queue[worst].Definition.priority && queue[i].Sequence > queue[worst].Sequence)) worst = i;
                if (pending.Definition.priority <= queue[worst].Definition.priority) return Reject("queue_full");
                Report("待機置換: " + queue[worst].Definition.id);
                queue.RemoveAt(worst);
            }
            queue.Add(pending); return true;
        }
        private void Start(Pending pending, bool shutdown = false)
        {
            var definition = pending.Definition;
            if (pending.Selected == null)
            {
                DialogueEntry dialogue = null;
                if (pending.Text == null) dialogues.TrySelect(definition.dialoguePool, locale, out dialogue, fallbackLocale);
                var payload = AttachmentComposition.Compose(pending.Payload, Resolve(definition.attachmentId), Resolve(dialogue?.attachmentId),
                    AttachmentComposition.LegacyVoice(definition.voice, definition.audio), AttachmentComposition.LegacyVoice(dialogue?.voice, dialogue?.audio));
                var voice = payload.Audio;
                pending.Selected = new PresentationRequest(First(definition.action, dialogue?.action, idleAction),
                    First(definition.expression, dialogue?.emotion), definition.effect, pending.Text ?? dialogue?.text,
                    voice.state == "value" ? voice.value : "", definition.presentation, definition.variant, payload);
                resolver.MarkStarted(definition);
            }
            var source = pending.Selected;
            // Replayは本文・添付を維持し、ハンドルIDだけを更新します。
            var request = new PresentationRequest(source.Action, source.Expression, source.Effect, source.Text, source.Voice,
                source.Presentation, source.Variant, source.Payload, source.RestartMotion, shutdown);
            double minimum = definition.durationSeconds;
            double limit = shutdown ? shutdownMaxWaitSeconds : maxWaitSeconds;
            if (request.Text.Length > 0)
            {
                double reading = request.Text.Length * (double)secondsPerCharacter;
                if (waitForScrolling && !shutdown)
                {
                    // スクロールの終端を実測する表示先では、長文の末尾で文字数分の待ち直しを避けます。
                    // Replay 時も同じ上限を使い、既に消費した時間は Tick 側で合算します。
                    reading = Math.Min(15, reading);
                    limit = Math.Max(limit, Math.Min(7200, request.Text.Length * 0.4));
                }
                minimum = Math.Max(minimum, Math.Max(minSpeechSeconds, reading));
            }
            var handle = presentation is IPresentationLifecycle lifecycle ? lifecycle.Begin(request) : new LegacyHandle(presentation, request);
            active = new Playback { Pending = pending, Handle = handle ?? throw new InvalidOperationException("提示ハンドルがありません。"),
                Started = clock.Now, Minimum = minimum, Shutdown = shutdown, Limit = limit };
        }
        private AttachmentTemplate Resolve(string id) => string.IsNullOrEmpty(id) ? null : resolveAttachment?.Invoke(id)?.Copy();
        private void Complete(bool success)
        {
            var completed = active.Pending.Definition;
            bool shutdown = active.Shutdown;
            active = null;
            if (shutdown) { queue.Clear(); return; }
            if (success && resolver.TryFollowUp(completed.followUp, out var followUp) && !ContainsEvent(followUp.eventId))
            {
                var pending = new Pending { Definition = followUp, Sequence = ++sequence };
                if (queue.Count == 0) { Start(pending); return; }
                Enqueue(pending);
            }
            int best = -1;
            for (int i = queue.Count - 1; i >= 0; i--)
                if (queue[i].Selected == null && !resolver.IsAvailable(queue[i].Definition)) queue.RemoveAt(i);
            for (int i = 0; i < queue.Count; i++)
                if (best < 0 || queue[i].Definition.priority > queue[best].Definition.priority ||
                    (queue[i].Definition.priority == queue[best].Definition.priority && queue[i].Sequence < queue[best].Sequence)) best = i;
            if (best >= 0) { var next = queue[best]; queue.RemoveAt(best); Start(next); return; }
            presentation.Present(new PresentationRequest(First(completed.returnAction, idleAction), restartMotion: false));
        }
        private bool ContainsEvent(string id)
        {
            if (active?.Pending.Definition.eventId == id) return true;
            foreach (var pending in queue) if (pending.Definition.eventId == id) return true;
            return false;
        }
        private bool Reject(string reason) { LastRejection = reason; Report("リアクション未受理: " + reason); return false; }
        private void Report(string value) { try { report?.Invoke(value); } catch (Exception) { /* 診断先の失敗で提示を停止しません。 */ } }
        private void ThrowIfDisposed() { if (disposed) throw new ObjectDisposedException(nameof(ReactionRuntime)); }
        private static string First(string a, string b, string c = "") => !string.IsNullOrEmpty(a) ? a : !string.IsNullOrEmpty(b) ? b : c;
        private sealed class LegacyHandle : IPresentationHandle
        {
            private readonly ICharacterPresentation view;
            public string RequestId { get; }
            public bool IsContentComplete => !(view is IPresentationCompletion completion) || completion.IsComplete;
            public PresentationStatus Status { get; private set; } = PresentationStatus.Playing;
            internal LegacyHandle(ICharacterPresentation view, PresentationRequest request) { this.view = view; RequestId = request.RequestId; view.Present(request); }
            public void RequestFinish() { if (Status == PresentationStatus.Playing) Status = PresentationStatus.Completed; }
            public void Cancel(PresentationStatus reason) { if (Status == PresentationStatus.Playing || Status == PresentationStatus.Exiting) { Status = reason; view.Clear(); } }
        }
    }
}
