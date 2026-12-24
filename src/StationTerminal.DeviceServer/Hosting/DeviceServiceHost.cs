using System;
using StationTerminal.Contracts;
using StationTerminal.DeviceServer.Services;
#if NETFRAMEWORK
using System.ServiceModel;
#else
using CoreWCF;
using CoreWCF.Configuration;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
#endif

namespace StationTerminal.DeviceServer.Hosting
{
    /// <summary>
    /// Serves <see cref="IDeviceService"/> on a net.tcp address without transport security: WCF's
    /// ServiceHost on .NET Framework, CoreWCF on .NET 8. Terminals cannot tell the two apart.
    /// </summary>
    public static class DeviceServiceHost
    {
        public static IDisposable Open(DeviceService service, string address)
        {
#if NETFRAMEWORK
            var host = new ServiceHost(service);
            host.AddServiceEndpoint(typeof(IDeviceService), new NetTcpBinding(SecurityMode.None), address);
            host.Open();
            return host;
#else
            var uri = new Uri(address);
            var builder = WebApplication.CreateBuilder();
            // The console belongs to the device server's own messages, as with ServiceHost.
            builder.Logging.ClearProviders();
            builder.WebHost.UseNetTcp(uri.Port);
            builder.Services.AddServiceModelServices();
            builder.Services.AddSingleton(service);
            var app = builder.Build();
            app.UseServiceModel(services =>
            {
                services.AddService<DeviceService>();
                services.AddServiceEndpoint<DeviceService, IDeviceService>(new NetTcpBinding(SecurityMode.None), uri.AbsolutePath);
            });
            app.StartAsync().GetAwaiter().GetResult();
            return new Running(app);
#endif
        }

#if !NETFRAMEWORK
        private sealed class Running : IDisposable
        {
            private readonly WebApplication app;

            public Running(WebApplication app)
            {
                this.app = app;
            }

            public void Dispose()
            {
                app.StopAsync().GetAwaiter().GetResult();
                ((IDisposable)app).Dispose();
            }
        }
#endif
    }
}
