using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace R6Tools.Services
{
	public class PingService
	{
		private const int MaxConcurrentPings = 4;
		private const int ProbeCount = 4;
		private const int TimeoutMs = 1200;
		private const int DnsTimeoutMs = 1500;
		private const int TargetPort = 443;

		private static readonly SemaphoreSlim ConcurrencyGate = new(MaxConcurrentPings, MaxConcurrentPings);

		/// <summary>
		/// Resolves DNS outside the timer and measures minimum TCP handshake RTT to match baseline server latency.
		/// </summary>
		public async Task<int> TestPingAsync(string endPoint)
		{
			if (string.IsNullOrWhiteSpace(endPoint))
			{
				return -1;
			}

			await ConcurrencyGate.WaitAsync().ConfigureAwait(false);
			try
			{
				IPAddress? targetIp = await ResolveTargetIpAsync(endPoint.Trim()).ConfigureAwait(false);
				if (targetIp == null)
				{
					return -1;
				}

				double minRttMs = double.MaxValue;
				int successCount = 0;

				for (int i = 0; i < ProbeCount; i++)
				{
					double? rttMs = await ProbeTcpConnectRttAsync(targetIp).ConfigureAwait(false);
					if (rttMs.HasValue)
					{
						if (rttMs.Value < minRttMs)
						{
							minRttMs = rttMs.Value;
						}
						successCount++;
					}
				}

				return successCount > 0 ? Math.Max(1, (int)Math.Round(minRttMs)) : -1;
			}
			finally
			{
				ConcurrencyGate.Release();
			}
		}

		private static async Task<IPAddress?> ResolveTargetIpAsync(string endPoint)
		{
			if (IPAddress.TryParse(endPoint, out IPAddress? parsedIp))
			{
				return parsedIp;
			}

			try
			{
				using var cts = new CancellationTokenSource(DnsTimeoutMs);
				IPAddress[] addresses = await Dns.GetHostAddressesAsync(endPoint, cts.Token).ConfigureAwait(false);
				foreach (IPAddress address in addresses)
				{
					if (address.AddressFamily == AddressFamily.InterNetwork)
					{
						return address;
					}
				}

				return addresses.Length > 0 ? addresses[0] : null;
			}
			catch (Exception)
			{
				return null;
			}
		}

		private static async Task<double?> ProbeTcpConnectRttAsync(IPAddress targetIp)
		{
			try
			{
				using var socket = new Socket(targetIp.AddressFamily, SocketType.Stream, ProtocolType.Tcp)
				{
					NoDelay = true
				};
				using var cts = new CancellationTokenSource(TimeoutMs);

				long startTimestamp = Stopwatch.GetTimestamp();
				await socket.ConnectAsync(targetIp, TargetPort, cts.Token).ConfigureAwait(false);
				return Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds;
			}
			catch (Exception)
			{
				return null;
			}
		}
	}
}
