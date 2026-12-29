using MyDesktopMaskot.Core;
using MyDesktopMaskot.Core.Capabilities;

namespace MyDesktopMaskot.Application
{
    /// <summary>Provider名に依存せず、型付き結果の各添付を提示へ変換します。</summary>
    public sealed class CapabilityPresentationMapper
    {
        /// <summary>成功結果の独立添付を複製し、共通の提示payloadへ変換します。失敗は添付なしです。</summary>
        public PresentationPayload Map(CapabilityResult result) => result == null || !result.IsSuccess ? null :
            new PresentationPayload(result.Image, result.Table, result.Audio);
    }
}
