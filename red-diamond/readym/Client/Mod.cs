using ReadyM.Api.DI;
using ReadyM.Cef.Rpc;
using ReadyM.SDK.Attributes;
namespace RedDiamond.Coop.Client;
[ModEntry] public sealed partial class Mod(IDependencyContainer services)
{
    private void Init() => services.RegisterSingleton<ICefRpcHandler>(services.Resolve<Lobby>());
}
