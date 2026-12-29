using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MyDesktopMaskot.Core;
using MyDesktopMaskot.Core.Capabilities;

namespace MyDesktopMaskot.Application
{
    /// <summary>所有スレッドで管理するセッションの処理段階です。</summary>
    public enum SessionPhase
    {
        /// <summary>登場演出中です。</summary>
        Starting,
        /// <summary>新規の操作を受け付ける待機状態です。</summary>
        Ready,
        /// <summary>外部機能の終端通知を待っています。</summary>
        Requesting,
        /// <summary>結果またはローカル応答を提示しています。</summary>
        Presenting,
        /// <summary>紹介イベントを順に提示しています。</summary>
        Showcase,
        /// <summary>新規受付を止めて終了提示を処理しています。</summary>
        Stopping,
        /// <summary>表示宛先を切り離し、所有資源を破棄済みです。</summary>
        Disposed
    }

    /// <summary>全状態変更をTickとコマンドの所有スレッドに限定します。workerはDTO受信箱だけを更新します。</summary>
    public sealed class MascotSession : IDisposable
    {
        private sealed class Completion
        {
            internal int Generation;
            internal string ExecutionId;
            internal bool Greeting;
            internal CapabilityResult Result;
        }
        private sealed class ProgressReceiver : IProgress<CapabilityProgress>
        {
            private readonly Action<CapabilityProgress> receive;
            internal ProgressReceiver(Action<CapabilityProgress> receive) { this.receive = receive; }
            public void Report(CapabilityProgress value) => receive(value);
        }
        private readonly CharacterContent content;
        private readonly CapabilityRegistry capabilities;
        private readonly ReactionRuntime reactions;
        private readonly IClock clock;
        private readonly Action<string> report;
        private readonly CapabilityPresentationMapper mapper = new CapabilityPresentationMapper();
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private readonly Queue<string> showcase = new Queue<string>();
        private readonly object inboxGate = new object();
        private readonly Queue<Completion> inbox = new Queue<Completion>();
        private readonly HashSet<string> interactionEvents;
        private CapabilityProgress latestProgress;
        private int progressGeneration;
        private string progressExecution;
        private bool inboxClosed;
        private int acceptedGeneration;
        private string acceptedExecution = "";
        private CancellationTokenSource requestCancellation;
        private bool showIntroduction, started, autoPolicySeen, previousAutoEnabled, previousRequireIdle;
        private double nextAutoTalk, lastInterval;
        private int requestGeneration;
        private string currentExecution = "", currentCapability = "";
        /// <summary>所有スレッドで管理する現在の処理段階です。</summary>
        public SessionPhase Phase { get; private set; } = SessionPhase.Starting;
        /// <summary>外部要求または表示が処理中かどうかです。</summary>
        public bool IsBusy => Phase != SessionPhase.Ready || reactions.IsBusy;
        /// <summary>終了提示が完了または期限に達し、最終解放へ進めるかどうかです。</summary>
        public bool IsShutdownComplete => Phase == SessionPhase.Stopping && !reactions.IsBusy;
        /// <summary>最後に受理しなかったコマンドの診断コードです。</summary>
        public string LastRejection { get; private set; } = "";
        /// <summary>個体定義、登録、提示、単調時計と任意の入力イベント許可一覧を接続します。</summary>
        public MascotSession(CharacterContent content, CapabilityRegistry capabilities, ReactionRuntime reactions,
            IClock clock, Action<string> report = null, IEnumerable<string> interactionEvents = null)
        {
            this.content = content ?? throw new ArgumentNullException(nameof(content));
            this.capabilities = capabilities ?? throw new ArgumentNullException(nameof(capabilities));
            this.reactions = reactions ?? throw new ArgumentNullException(nameof(reactions));
            this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
            this.report = report;
            this.interactionEvents = new HashSet<string>(interactionEvents ?? new[] { "user.interacted" }, StringComparer.Ordinal);
        }
        /// <summary>登場演出を開始し、その後に挨拶または紹介列へ進みます。一度だけ呼べます。</summary>
        public void Start(bool runShowcase)
        {
            if (Phase == SessionPhase.Disposed) throw new ObjectDisposedException(nameof(MascotSession));
            if (started || Phase != SessionPhase.Starting) throw new InvalidOperationException("セッションは一度だけ開始できます。");
            started = true; showIntroduction = runShowcase;
            foreach (var eventId in content.showcaseEvents ?? Array.Empty<string>()) showcase.Enqueue(eventId);
            Publish("lifecycle.startup");
        }
        /// <summary>モーダル中も終端通知・取消・終了は処理します。進捗は最新一件に集約します。</summary>
        public void Tick(bool autoTalkEnabled, double intervalSeconds, bool requireIdle, bool inputBlocked)
        {
            if (Phase == SessionPhase.Disposed) return;
            DrainInbox();
            if (!started && Phase != SessionPhase.Stopping) return;
            try { reactions.Tick(); }
            catch (Exception exception) { Report("リアクション更新失敗: " + exception.Message); ClearReactions(); }
            if (double.IsNaN(intervalSeconds) || double.IsInfinity(intervalSeconds)) throw new ArgumentOutOfRangeException(nameof(intervalSeconds));
            double interval = Math.Max(1, intervalSeconds);
            if (!autoPolicySeen || lastInterval != interval || previousAutoEnabled != autoTalkEnabled || previousRequireIdle != requireIdle)
            {
                autoPolicySeen = true; previousAutoEnabled = autoTalkEnabled; previousRequireIdle = requireIdle;
                lastInterval = interval; nextAutoTalk = clock.Now + interval;
            }
            if (Phase == SessionPhase.Stopping || Phase == SessionPhase.Requesting) return;
            if (Phase == SessionPhase.Starting && !reactions.IsBusy && !inputBlocked)
            {
                if (showIntroduction) Phase = SessionPhase.Showcase;
                else BeginRequest(content.conversationCapabilityId, content.greetingPrompt, true);
            }
            if (Phase == SessionPhase.Showcase && !reactions.IsBusy && !inputBlocked)
            {
                if (showcase.Count > 0) Publish(showcase.Dequeue()); else ReturnToReady(interval);
            }
            if (Phase == SessionPhase.Presenting && !reactions.IsBusy) ReturnToReady(interval);
            if (Phase == SessionPhase.Ready && autoTalkEnabled && !inputBlocked && (!requireIdle || !reactions.IsBusy) && clock.Now >= nextAutoTalk)
            {
                nextAutoTalk = clock.Now + interval;
                BeginRequest(content.conversationCapabilityId, content.autonomousPrompt, false);
            }
        }
        /// <summary>設定された会話機能へ手動要求を渡します。機能一覧と同じ受付経路を通します。</summary>
        public bool RequestSpeech(string prompt = null) => RequestCapability(content.conversationCapabilityId,
            string.IsNullOrWhiteSpace(prompt) ? content.manualPrompt : prompt);
        /// <summary>手動・Tray・機能一覧の共通受付です。未登録・Busy・終了中を区別します。</summary>
        public bool RequestCapability(string capabilityId, string input = null, bool inputBlocked = false)
        {
            if (!started || Phase == SessionPhase.Stopping || Phase == SessionPhase.Disposed) return Reject("stopping_or_not_started");
            if (inputBlocked) return Reject("modal");
            if (IsBusy) return Reject("session_busy");
            if (!capabilities.Contains(capabilityId)) return Reject("unregistered");
            if (capabilities.IsBusy(capabilityId)) return Reject("provider_busy");
            BeginRequest(capabilityId, input ?? "", false); return true;
        }
        /// <summary>登録された意味イベントだけを受け付けます。通信中の操作は保留せず破棄します。</summary>
        public bool TryPublishInteraction(string eventId = "user.interacted", bool inputBlocked = false)
        {
            if (!started || inputBlocked || (Phase != SessionPhase.Ready && Phase != SessionPhase.Presenting)) return Reject("interaction_blocked");
            if (string.IsNullOrEmpty(eventId) || !interactionEvents.Contains(eventId)) return Reject("unregistered_interaction");
            return Publish(eventId);
        }
        /// <summary>変更されたProviderの実行だけを取り消します。位置保存等から呼びません。</summary>
        public void InvalidateCapability(string capabilityId)
        {
            if (Phase == SessionPhase.Requesting && currentCapability == capabilityId) Cancel();
        }
        /// <summary>実行世代を更新して現在の要求と提示を取消し、待機へ戻します。</summary>
        public void Cancel()
        {
            if (!started || Phase == SessionPhase.Disposed || Phase == SessionPhase.Stopping) return;
            ++requestGeneration; currentExecution = ""; CancelRequest(); ClearReactions(); ReturnToReady(Math.Max(1, lastInterval));
        }
        /// <summary>新規受付を停止し、旧要求の取消後に容量制限を受けない終了提示を開始します。</summary>
        public void BeginShutdown()
        {
            if (Phase == SessionPhase.Disposed || Phase == SessionPhase.Stopping) return;
            ++requestGeneration; currentExecution = ""; Phase = SessionPhase.Stopping;
            capabilities.StopAccepting(); CancelRequest();
            try { reactions.BeginShutdown(); } catch (Exception exception) { Report("終了提示失敗: " + exception.Message); ClearReactions(); }
        }
        private void BeginRequest(string capabilityId, string prompt, bool greeting)
        {
            Phase = SessionPhase.Requesting;
            ClearReactions(); Publish("capability.started");
            var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            requestCancellation = cancellation;
            int generation = ++requestGeneration;
            var request = new CapabilityRequest(capabilityId, prompt, content.systemPrompt);
            currentExecution = request.ExecutionId; currentCapability = capabilityId;
            lock (inboxGate) { acceptedGeneration = generation; acceptedExecution = request.ExecutionId; latestProgress = null; }
            var progress = new ProgressReceiver(value =>
            {
                lock (inboxGate)
                {
                    if (inboxClosed || generation != acceptedGeneration || request.ExecutionId != acceptedExecution) return;
                    latestProgress = value; progressGeneration = generation; progressExecution = request.ExecutionId;
                }
            });
            _ = ReceiveAsync(request, greeting, generation, cancellation, progress);
        }
        private async Task ReceiveAsync(CapabilityRequest request, bool greeting, int generation, CancellationTokenSource cancellation,
            IProgress<CapabilityProgress> progress)
        {
            CapabilityResult result;
            try { result = await capabilities.ExecuteAsync(request, cancellation.Token, progress).ConfigureAwait(false); }
            catch (Exception exception) { result = CapabilityResult.Failure("application_error", exception.GetType().Name).WithExecution(request.ExecutionId); }
            lock (inboxGate)
            {
                if (!inboxClosed && generation == acceptedGeneration && request.ExecutionId == acceptedExecution) inbox.Enqueue(new Completion { Generation = generation, ExecutionId = request.ExecutionId, Greeting = greeting, Result = result });
            }
            // CTSは所有スレッド側の終端drainまたは取消で解放します。workerで設定・表示を変更しません。
        }
        private void DrainInbox()
        {
            while (true)
            {
                Completion completion;
                lock (inboxGate)
                {
                    if (inbox.Count == 0) break;
                    completion = inbox.Dequeue();
                }
                if (completion.Generation != requestGeneration || completion.ExecutionId != currentExecution || Phase != SessionPhase.Requesting) continue;
                requestCancellation?.Dispose(); requestCancellation = null;
                ClearReactions();
                var result = completion.Result;
                if (result.Status == CapabilityStatus.Cancelled || result.Status == CapabilityStatus.Disposed) { ReturnToReady(Math.Max(1, lastInterval)); continue; }
                string eventId = completion.Greeting ? (result.IsSuccess ? "greeting.completed" : "greeting.failed") :
                    (result.IsSuccess ? "capability.completed" : "capability.failed");
                if (!result.IsSuccess) Report("機能失敗 " + result.ExecutionId + ": " + result.ErrorCode + " / " + result.ErrorMessage);
                Publish(eventId, result.IsSuccess ? result.Text : FailureText(result), mapper.Map(result));
                Phase = SessionPhase.Presenting;
            }
            CapabilityProgress value; int generation; string execution;
            lock (inboxGate) { value = latestProgress; generation = progressGeneration; execution = progressExecution; latestProgress = null; }
            if (value != null && generation == requestGeneration && execution == currentExecution && Phase == SessionPhase.Requesting)
                Report("機能進捗 " + execution + ": " + value.Stage);
        }
        // 実行環境の内部例外は表示せず、利用者向けの診断または個体のオフライン台詞を選びます。
        private static string FailureText(CapabilityResult result)
        {
            if (!string.IsNullOrWhiteSpace(result.Text)) return result.Text;
            return result.ErrorCode switch
            {
                "common_timeout" => "応答が時間内に届きませんでした。通信時間の設定を確認してください。",
                "provider_unavailable" => "機能を利用できません。接続先の設定を確認してください。",
                "provider_busy" => "前の処理が終わるまで少しお待ちください。",
                _ => null
            };
        }
        private bool Publish(string eventId, string text = null, PresentationPayload payload = null)
        {
            try
            {
                bool accepted = reactions.Publish(eventId, text, payload);
                if (!accepted) Report("リアクション未受理: " + eventId);
                return accepted;
            }
            catch (Exception exception) { Report("リアクション表示失敗: " + exception.Message); ClearReactions(); return false; }
        }
        private void ClearReactions()
        {
            try { reactions.CancelAll(); } catch (Exception exception) { Report("リアクション消去失敗: " + exception.Message); }
        }
        private void CancelRequest()
        {
            lock (inboxGate) { acceptedExecution = ""; latestProgress = null; }
            var cancellation = requestCancellation; requestCancellation = null;
            if (cancellation == null) return;
            try { cancellation.Cancel(); } catch (Exception exception) { Report("機能取消失敗: " + exception.GetType().Name); }
            finally { cancellation.Dispose(); }
        }
        private bool Reject(string reason) { LastRejection = reason; Report("要求未受理: " + reason); return false; }
        private void Report(string message) { try { report?.Invoke(message); } catch (Exception) { /* 診断sinkはセッション進行を停止しません。 */ } }
        private void ReturnToReady(double interval) { Phase = SessionPhase.Ready; nextAutoTalk = clock.Now + interval; }
        /// <summary>表示宛先を切り離し、取消源と所有する提示を冪等に解放します。</summary>
        public void Dispose()
        {
            if (Phase == SessionPhase.Disposed) return;
            Phase = SessionPhase.Disposed; ++requestGeneration;
            lock (inboxGate) { inboxClosed = true; inbox.Clear(); latestProgress = null; }
            CancelRequest();
            try { lifetime.Cancel(); } catch (Exception exception) { Report("セッション取消失敗: " + exception.GetType().Name); }
            try { reactions.Dispose(); } finally { lifetime.Dispose(); }
        }
    }
}
