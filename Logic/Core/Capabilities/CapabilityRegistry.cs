using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace MyDesktopMaskot.Core.Capabilities
{
    /// <summary>実Task寿命と呼出側の期限を分離します。Providerは速やかにTaskを返す契約です。</summary>
    public sealed class CapabilityRegistry : IDisposable
    {
        private sealed class Entry
        {
            internal ICapability Provider;
            internal bool Busy;
            internal bool Disposed;
        }
        private readonly object gate = new object();
        private readonly Dictionary<string, Entry> providers = new Dictionary<string, Entry>(StringComparer.Ordinal);
        private readonly CancellationTokenSource stop = new CancellationTokenSource();
        private bool stopped, disposed, stopDisposed, stopCancelling;
        private int callers;
        private readonly Queue<string> diagnostics = new Queue<string>();
        /// <summary>worker診断を所有スレッドで取得します。</summary>
        public string[] DrainDiagnostics() { lock (gate) { var values = diagnostics.ToArray(); diagnostics.Clear(); return values; } }
        /// <summary>新規要求に適用する共通期限です。実行中の期限は延長しません。</summary>
        public double ExecutionTimeoutSeconds { get; set; } = 30;
        /// <summary>初期化時にProviderを登録します。同一IDの再登録で実Taskの寿命を迂回できません。</summary>
        public void Register(ICapability capability)
        {
            if (capability == null) throw new ArgumentNullException(nameof(capability));
            if (string.IsNullOrWhiteSpace(capability.Id)) throw new ArgumentException("機能識別子が必要です。");
            lock (gate)
            {
                if (stopped) throw new ObjectDisposedException(nameof(CapabilityRegistry));
                providers.Add(capability.Id, new Entry { Provider = capability });
            }
        }
        /// <summary>通信を開始せず、指定IDの登録有無を調べます。</summary>
        public bool Contains(string id) { lock (gate) return id != null && providers.ContainsKey(id); }
        /// <summary>指定登録の実Taskがまだ終了していないかを調べます。</summary>
        public bool IsBusy(string id) { lock (gate) return providers.TryGetValue(id, out var entry) && entry.Busy; }
        /// <summary>共通期限・取消・受付停止と実Task終了を分離して機能を実行します。</summary>
        public async Task<CapabilityResult> ExecuteAsync(CapabilityRequest request, CancellationToken cancellationToken,
            IProgress<CapabilityProgress> progress = null)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            var elapsed = Stopwatch.StartNew();
            Entry entry;
            lock (gate)
            {
                if (stopped) return Failure(request, "disposed", "機能の新規受付を終了しました。");
                if (cancellationToken.IsCancellationRequested) return Failure(request, "cancelled", "機能を取り消しました。");
                if (!providers.TryGetValue(request.CapabilityId, out entry)) return Failure(request, "unregistered", "要求機能が登録されていません。");
                if (entry.Busy) return Failure(request, "provider_busy", "前回の実処理が終了していません。");
                entry.Busy = true;
                callers++;
            }
            var actualCancellation = new CancellationTokenSource();
            var cancellationGate = new object();
            bool cancellingActual = false, actualFinished = false, actualDisposed = false;
            Action releaseCancellation = () =>
            {
                lock (cancellationGate)
                {
                    actualFinished = true;
                    if (!cancellingActual && !actualDisposed) { actualDisposed = true; actualCancellation.Dispose(); }
                }
            };
            var winner = new TaskCompletionSource<CapabilityResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            // 最初の通知だけが終端理由を確定します。期限終了でもBusyは実Task完了まで保持します。
            Action<string, string> terminate = (code, message) =>
            {
                if (winner.TrySetResult(Failure(request, code, message, elapsed.Elapsed.TotalSeconds)))
                {
                    lock (cancellationGate)
                    {
                        if (actualDisposed) return;
                        cancellingActual = true;
                        try { actualCancellation.Cancel(); }
                        catch (AggregateException) { lock (gate) diagnostics.Enqueue("Provider取消コールバック失敗: " + request.ExecutionId); }
                        finally
                        {
                            cancellingActual = false;
                            if (actualFinished && !actualDisposed) { actualDisposed = true; actualCancellation.Dispose(); }
                        }
                    }
                }
            };
            double seconds = ExecutionTimeoutSeconds;
            if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds <= 0 || seconds > 600) seconds = 30;
            CancellationTokenRegistration cancelled = default(CancellationTokenRegistration), stopping = default(CancellationTokenRegistration);
            Timer timer = null;
            try
            {
                cancelled = cancellationToken.Register(() => terminate("cancelled", "機能を取り消しました。"));
                stopping = stop.Token.Register(() => terminate("disposed", "機能の受付と表示を終了しました。"));
                timer = new Timer(_ => terminate("common_timeout", "機能が共通期限を超えました。"), null, TimeSpan.FromSeconds(seconds), Timeout.InfiniteTimeSpan);
                Task<CapabilityResult> operation;
                try
                {
                    if (!entry.Provider.IsAvailable) operation = Task.FromResult(Failure(request, "provider_unavailable", "登録機能は現在無効です。"));
                    else if (winner.Task.IsCompleted) operation = Task.FromResult(Failure(request, "cancelled", "開始前に取り消しました。"));
                    else operation = entry.Provider.ExecuteAsync(request, actualCancellation.Token, progress) ??
                        Task.FromResult(Failure(request, "invalid_result", "機能がTaskを返しませんでした。"));
                }
                catch (Exception exception)
                { operation = Task.FromException<CapabilityResult>(exception); }
                _ = operation.ContinueWith(completed =>
                {
                    CapabilityResult result;
                    if (completed.IsCanceled) result = Failure(request, "cancelled", "Providerが処理を取り消しました。");
                    else if (completed.IsFaulted)
                    {
                        var exception = completed.Exception;
                        result = Failure(request, "provider_error", "Provider例外: " + exception.GetBaseException().GetType().Name);
                    }
                    else result = (completed.GetAwaiter().GetResult() ?? CapabilityResult.Failure("invalid_result", "機能が結果を返しませんでした。")).WithExecution(request.ExecutionId, elapsed.Elapsed.TotalSeconds);
                    winner.TrySetResult(result);
                    releaseCancellation();
                    ICapability release = null;
                    lock (gate)
                    {
                        entry.Busy = false;
                        if (disposed && !entry.Disposed) { entry.Disposed = true; release = entry.Provider; }
                    }
                    DisposeProvider(release);
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                return await winner.Task.ConfigureAwait(false);
            }
            finally
            {
                timer?.Dispose(); cancelled.Dispose(); stopping.Dispose();
                lock (gate) { callers--; ReleaseStopIfFinished(); }
            }
        }
        /// <summary>新規受付を止め、待機を終了します。実Providerの破棄は最終Disposeまで待ちます。</summary>
        public void StopAccepting()
        {
            lock (gate) { if (stopped) return; stopped = true; stopCancelling = true; }
            try { stop.Cancel(); }
            catch (AggregateException) { lock (gate) diagnostics.Enqueue("Provider停止通知の一部が失敗しました。"); }
            finally { lock (gate) { stopCancelling = false; ReleaseStopIfFinished(); } }
        }
        /// <summary>実行中Providerは実Task完了後に一度だけ解放します。無期限Taskの強制停止は保証しません。</summary>
        public void Dispose()
        {
            StopAccepting();
            var release = new List<ICapability>();
            lock (gate)
            {
                if (disposed) return;
                disposed = true;
                foreach (var entry in providers.Values)
                {
                    if (!entry.Busy && !entry.Disposed) { entry.Disposed = true; release.Add(entry.Provider); }
                    else if (entry.Busy) diagnostics.Enqueue("Provider実Task残存: " + entry.Provider.Id + "。表示切離し済み、完了後に解放します。");
                }
                ReleaseStopIfFinished();
            }
            foreach (var provider in release) DisposeProvider(provider);
            // stopは実行側の登録解除と競合するため、実Taskが残る場合もトークン源の寿命を維持します。
        }
        private void ReleaseStopIfFinished()
        {
            if (disposed && callers == 0 && !stopDisposed && !stopCancelling) { stopDisposed = true; stop.Dispose(); }
        }
        private static CapabilityResult Failure(CapabilityRequest request, string code, string text, double seconds = 0) => CapabilityResult.Failure(code, text).WithExecution(request.ExecutionId, seconds);
        private void DisposeProvider(ICapability provider)
        {
            try { (provider as IDisposable)?.Dispose(); }
            catch (Exception exception) { lock (gate) diagnostics.Enqueue("Provider解放失敗: " + exception.GetType().Name); }
        }
    }
}
