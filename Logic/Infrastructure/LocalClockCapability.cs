using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using MyDesktopMaskot.Core;
using MyDesktopMaskot.Core.Capabilities;

namespace MyDesktopMaskot.Infrastructure.Capabilities
{
    /// <summary>通信不要の第二Providerです。共有時計画像と日時表を共通結果として返します。</summary>
    public sealed class LocalClockCapability : ICapability
    {
        private readonly Func<DateTimeOffset> now;
        /// <summary>現在時刻の取得手段を注入します。未指定時はOSのローカル日時を使用します。</summary>
        public LocalClockCapability(Func<DateTimeOffset> now = null) { this.now = now ?? (() => DateTimeOffset.Now); }
        /// <summary>共通受付に登録するローカル時刻機能IDです。</summary>
        public string Id => "information.local-time";
        /// <summary>ネット接続や個体資産に依存せず常に利用可能です。</summary>
        public bool IsAvailable => true;
        /// <summary>固定可能な時計から本文・日時表・共有時計画像IDを生成します。通信は行いません。</summary>
        public Task<CapabilityResult> ExecuteAsync(CapabilityRequest request, CancellationToken cancellationToken, IProgress<CapabilityProgress> progress = null)
        {
            if (cancellationToken.IsCancellationRequested) return Task.FromResult(CapabilityResult.Failure("cancelled", "時計取得を取り消しました。"));
            var value = now();
            var table = new TableData
            {
                columns = new[] { new TableColumn { title = "項目" }, new TableColumn { title = "値", width = 2 } },
                rows = new[]
                {
                    new TableRow { cells = new[] { "日付", value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) } },
                    new TableRow { cells = new[] { "時刻", value.ToString("HH:mm:ss", CultureInfo.InvariantCulture) } },
                    new TableRow { cells = new[] { "曜日", value.ToString("dddd", CultureInfo.GetCultureInfo("ja-JP")) } },
                    new TableRow { cells = new[] { "UTC差", value.ToString("zzz", CultureInfo.InvariantCulture) } }
                }
            };
            return Task.FromResult(CapabilityResult.Success("現在のローカル時刻です。", AssetAttachment.Value("shared.clock"), TableAttachment.Value(table)));
        }
    }
}
