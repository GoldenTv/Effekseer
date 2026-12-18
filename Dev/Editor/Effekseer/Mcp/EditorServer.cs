using System;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Effekseer.Mcp
{
	internal sealed class EditorServer : IDisposable
	{
		internal const int DefaultPort = 37260;
		internal static readonly int RegisteredToolCount = typeof(EditorTools)
			.GetMethods(BindingFlags.Public | BindingFlags.Instance)
			.Count(m => m.GetCustomAttribute<McpServerToolAttribute>() != null);

		internal int Port { get; }
		internal string EndpointUrl => $"http://127.0.0.1:{Port}/mcp";
		internal long RequestCount => Interlocked.Read(ref requestCount);
		internal string LastRequestTool => Volatile.Read(ref lastRequestTool);
		internal string LastRequestTime => Volatile.Read(ref lastRequestTime);

		long requestCount;
		string lastRequestTool = string.Empty;
		string lastRequestTime = string.Empty;
		readonly WebApplication host;
		readonly Channel<Action> pending = Channel.CreateBounded<Action>(64);
		readonly CancellationTokenSource shutdown = new CancellationTokenSource();

		internal EditorServer(int port = DefaultPort)
		{
			Port = port;
			var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
			{
				ContentRootPath = AppContext.BaseDirectory,
			});
			// The editor's listener must stay local regardless of ASP.NET hosting defaults.
			builder.Configuration.Sources.Clear();
			builder.Logging.ClearProviders();
			builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, Port));
			builder.Services.AddMcpServer(options =>
			{
				options.ServerInfo = new Implementation { Name = "Effekseer", Version = Core.Version };
			})
			.WithHttpTransport(options => options.Stateless = true)
			.WithTools(new EditorTools(this));

			host = builder.Build();
			host.Use(async (context, next) =>
			{
				var request = context.Request;
				var hostOk = request.Host == new HostString("127.0.0.1", Port) ||
					request.Host == new HostString("localhost", Port);
				var originOk = !request.Headers.ContainsKey("Origin") ||
					request.Headers.Origin == $"http://127.0.0.1:{Port}" ||
					request.Headers.Origin == $"http://localhost:{Port}";
				if (!hostOk || !originOk)
				{
					context.Response.StatusCode = StatusCodes.Status403Forbidden;
					return;
				}

				await next(context);
			});
			host.MapMcp("/mcp");
		}

		internal void Start()
		{
			host.StartAsync().GetAwaiter().GetResult();
		}

		// Schedule one operation per rendered frame so a capture sees the preceding edit or seek.
		internal void Update()
		{
			if (pending.Reader.TryRead(out var execute)) execute();
		}

		internal async Task<T> InvokeAsync<T>(Func<T> action, CancellationToken cancellationToken,
			[CallerMemberName] string caller = null, bool trackStats = true, int timeoutSeconds = 5)
		{
			if (trackStats && !string.IsNullOrEmpty(caller))
			{
				Interlocked.Increment(ref requestCount);
				Volatile.Write(ref lastRequestTool, caller);
				Volatile.Write(ref lastRequestTime, DateTime.Now.ToString("HH:mm:ss"));
			}
			using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, shutdown.Token);
			timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
			var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);

			// A timed-out request must never apply an edit after a modal dialog closes.
			using var registration = timeout.Token.Register(() =>
			{
				if (Interlocked.Exchange(ref action, null) == null) return;
				if (cancellationToken.IsCancellationRequested || shutdown.IsCancellationRequested)
					result.TrySetCanceled();
				else
					result.TrySetException(new McpException("The editor did not respond. Close any open dialogs and retry."));
			});

			void Execute()
			{
				var run = Interlocked.Exchange(ref action, null);
				if (run == null) return;
				try
				{
					result.SetResult(run());
				}
				catch (Exception e)
				{
					result.SetException(e);
				}
			}

			if (!pending.Writer.TryWrite(Execute)) throw new McpException("The editor is busy. Try again later.");
			return await result.Task;
		}

		public void Dispose()
		{
			pending.Writer.TryComplete();
			shutdown.Cancel();
			using var stopCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
			host.StopAsync(stopCts.Token).GetAwaiter().GetResult();
			host.DisposeAsync().AsTask().GetAwaiter().GetResult();
			shutdown.Dispose();
		}
	}
}
