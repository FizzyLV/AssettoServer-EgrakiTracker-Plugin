using AssettoServer.Server.Plugin;
using Autofac;
using Microsoft.Extensions.Hosting;

namespace EgrakiTracker;

public class EgrakiTrackerModule : AssettoServerModule<EgrakiTrackerConfiguration>
{
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterType<EgrakiScoreRepository>().AsSelf().SingleInstance();
        builder.RegisterType<EgrakiTracker>().AsSelf().As<IHostedService>().SingleInstance();
        builder.RegisterType<TandemTracker>().AsSelf().As<IHostedService>().SingleInstance();
        builder.RegisterType<EgrakiLeaderboardController>().AsSelf();
    }
}