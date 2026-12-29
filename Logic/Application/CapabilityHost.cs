using System;
using System.Collections.Generic;
using MyDesktopMaskot.Core.Capabilities;

namespace MyDesktopMaskot.Application
{
    /// <summary>通信を開始せず参照できる登録記述です。</summary>
    public sealed class CapabilityRegistration
    {
        /// <summary>登録と実行に使用する安定した機能IDです。</summary>
        public string Id { get; }
        /// <summary>機能一覧に表示する名称です。</summary>
        public string DisplayName { get; }
        /// <summary>この登録が所有する実装です。実行はRegistryを経由します。</summary>
        public ICapability Provider { get; }
        /// <summary>接続を行わず、現在の設定による利用可否を取得します。</summary>
        public bool IsAvailable => Provider.IsAvailable;
        internal CapabilityRegistration(ICapability provider, string displayName) { Provider = provider; Id = provider.Id; DisplayName = displayName ?? provider.Id; }
    }
    /// <summary>登録集合と全Providerの寿命を所有します。Registryには表示変換器を持ち込みません。</summary>
    public sealed class CapabilityHost : IDisposable
    {
        private readonly List<CapabilityRegistration> registrations = new List<CapabilityRegistration>();
        /// <summary>登録済み機能の期限・取消・実Task寿命を調停します。</summary>
        public CapabilityRegistry Registry { get; } = new CapabilityRegistry();
        /// <summary>登録順の機能記述を取得します。通信を開始しません。</summary>
        public IReadOnlyList<CapabilityRegistration> Registrations => registrations.AsReadOnly();
        /// <summary>実装と表示名を登録します。同一IDの置換や重複は拒否します。</summary>
        public void Register(ICapability provider, string displayName = null)
        {
            Registry.Register(provider); registrations.Add(new CapabilityRegistration(provider, displayName));
        }
        /// <summary>蓄積された純粋な診断文字列を所有スレッドで取り出します。</summary>
        public string[] DrainDiagnostics() => Registry.DrainDiagnostics();
        /// <summary>終了開始時に新規受付を止め、呼出側の待機を打ち切ります。</summary>
        public void StopAccepting() => Registry.StopAccepting();
        /// <summary>全登録の寿命を終了します。実行中の資源解放は実Task終了後へ延期します。</summary>
        public void Dispose() => Registry.Dispose();
    }
}
