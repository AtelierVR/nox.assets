using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using Nox.CCK.Network.Assets;
using Nox.CCK.Utils;
using Nox.Network.Assets;
using Nox.Servers;
using UnityEngine.Events;
using Logger = Nox.CCK.Utils.Logger;

namespace Nox.Assets.Runtime.Events {
	internal sealed class AssetEvents : IAssetEventsAPI {
		public const string LOG_TAG = "AssetEvents";

		public const string CHANGED = "asset.changed";

		private static readonly string[] _kinds = {
			"created",
			"updated",
			"removed",
			"releases.created",
			"releases.updated",
			"files.created",
			"files.updated"
		};

		private readonly Func<IServerEventsAPI> _resolve;
		private readonly Action<IAssetEvent> _emit;
		private readonly object _gate = new();
		private readonly Dictionary<string, int> _watched = new(StringComparer.OrdinalIgnoreCase);
		private readonly HashSet<string> _bound = new(StringComparer.OrdinalIgnoreCase);

		private IServerEventsAPI _events;

		public UnityEvent<IAssetEvent> OnEvent { get; } = new UnityEvent<IAssetEvent>();

		public AssetEvents(Func<IServerEventsAPI> resolve, Action<IAssetEvent> emit = null) {
			_resolve = resolve;
			_emit = emit;
			_changedHandler = OnChanged;
		}

		private readonly Action<SocketPacket<AssetChangedFrame>> _changedHandler;

		public IReadOnlyCollection<string> Watched {
			get {
				lock (_gate)
					return new List<string>(_watched.Keys).ToArray();
			}
		}

		public void Watch(string type) {
			if (string.IsNullOrEmpty(type))
				return;

			lock (_gate) {
				if (_watched.TryGetValue(type, out var count)) {
					_watched[type] = count + 1;
					return;
				}

				_watched[type] = 1;
			}

			EnsureBound();
			Bind(type);
		}

		public void Unwatch(string type) {
			if (string.IsNullOrEmpty(type))
				return;

			lock (_gate) {
				if (!_watched.TryGetValue(type, out var count))
					return;

				if (count > 1) {
					_watched[type] = count - 1;
					return;
				}

				_watched.Remove(type);
			}

			var events = Events;

			foreach (var kind in _kinds) {
				var frame = Frame(type, kind);

				if (events == null) {
					lock (_gate)
						_bound.Remove(frame);

					continue;
				}

				events.Unsubscribe(frame);
			}
		}

		public async UniTask<IAssetFile> WaitFile(
			string type,
			uint fileId,
			string fileName,
			TimeSpan timeout,
			CancellationToken token = default
		) {
			if (string.IsNullOrEmpty(type))
				return null;

			var source = new UniTaskCompletionSource<IAssetFile>();

			void Listener(IAssetEvent e) {
				if (e == null || e.File == null)
					return;

				if (e.Kind != AssetEventKind.FileCreated && e.Kind != AssetEventKind.FileUpdated)
					return;

				if (!string.Equals(e.Type, type, StringComparison.OrdinalIgnoreCase))
					return;

				if (fileId != 0 && e.File.Id != fileId)
					return;

				if (fileId == 0 && !string.IsNullOrEmpty(fileName)
					&& !string.Equals(e.File.Name, fileName, StringComparison.Ordinal))
					return;

				source.TrySetResult(e.File);
			}

			var watched = IsWatched(type);

			if (!watched)
				Watch(type);

			OnEvent.AddListener(Listener);

			try {
				var (pushed, file) = await UniTask.WhenAny(
					source.Task,
					UniTask.Delay(timeout, ignoreTimeScale: true, cancellationToken: token)
				);

				return pushed ? file : null;
			} catch (OperationCanceledException) {
				return null;
			} finally {
				OnEvent.RemoveListener(Listener);

				if (!watched)
					Unwatch(type);
			}
		}

		private bool IsWatched(string type) {
			lock (_gate)
				return _watched.ContainsKey(type);
		}

		public void Dispose() {
			var events = Events;

			foreach (var type in Watched)
				if (events != null)
					foreach (var kind in _kinds)
						events.Unsubscribe(Frame(type, kind));

			events?.Off(CHANGED, _changedHandler);

			lock (_gate) {
				_watched.Clear();
				_bound.Clear();
			}

			OnEvent.RemoveAllListeners();
			_events = null;
		}

		private static string Frame(string type, string kind)
			=> $"{type}.{kind}";

		private IServerEventsAPI Events {
			get {
				if (_events != null)
					return _events;

				_events = _resolve?.Invoke();
				return _events;
			}
		}

		private void EnsureBound() {
			var events = Events;

			if (events == null || !Register(CHANGED))
				return;

			events.On(CHANGED, _changedHandler);
		}

		private void Bind(string type) {
			var events = Events;

			if (events == null) {
				Logger.LogWarning("No server connection available: the asset frames stay on the polling path.", tag: LOG_TAG);
				return;
			}

			Bind<BaseAsset>(events, type, "created",
				(t, asset) => asset.Id == 0 && string.IsNullOrEmpty(asset.Name)
					? null
					: new AssetEvent(AssetEventKind.Created, t, asset.Id, asset.Name) { Asset = asset });

			Bind<BaseAsset>(events, type, "updated",
				(t, asset) => asset.Id == 0 && string.IsNullOrEmpty(asset.Name)
					? null
					: new AssetEvent(AssetEventKind.Updated, t, asset.Id, asset.Name) { Asset = asset });

			Bind<AssetRemovedFrame>(events, type, "removed",
				(t, frame) => frame.id == 0
					? null
					: new AssetEvent(
						AssetEventKind.Removed,
						string.IsNullOrEmpty(frame.type) ? t : frame.type,
						frame.id,
						null
					));

			Bind<AssetRelease>(events, type, "releases.created",
				(t, release) => release.Id == 0 && string.IsNullOrEmpty(release.Name)
					? null
					: new AssetEvent(AssetEventKind.ReleaseCreated, t, 0u, release.Name) { Release = release });

			Bind<AssetRelease>(events, type, "releases.updated",
				(t, release) => release.Id == 0 && string.IsNullOrEmpty(release.Name)
					? null
					: new AssetEvent(AssetEventKind.ReleaseUpdated, t, 0u, release.Name) { Release = release });

			Bind<AssetFile>(events, type, "files.created",
				(t, file) => file.Id == 0 && string.IsNullOrEmpty(file.Name)
					? null
					: new AssetEvent(AssetEventKind.FileCreated, t, 0u, file.Name) { File = file });

			Bind<AssetFile>(events, type, "files.updated",
				(t, file) => file.Id == 0 && string.IsNullOrEmpty(file.Name)
					? null
					: new AssetEvent(AssetEventKind.FileUpdated, t, 0u, file.Name) { File = file });
		}

		private void Bind<T>(
			IServerEventsAPI events,
			string type,
			string kind,
			Func<string, T, AssetEvent> factory
		) where T : class {
			var frame = Frame(type, kind);

			if (Register(frame))
				events.On<T>(
					frame,
					packet => {
						var payload = packet?.payload;

						if (payload == null)
							return;

						var e = factory(type, payload);

						if (e != null)
							Publish(e);
					}
				);

			events.Subscribe(frame);
		}

		private bool Register(string frame) {
			lock (_gate)
				return _bound.Add(frame);
		}

		private void OnChanged(SocketPacket<AssetChangedFrame> packet) {
			var frame = packet?.payload;

			if (frame == null || string.IsNullOrEmpty(frame.type))
				return;

			Publish(new AssetEvent(AssetEventKind.Changed, frame.type, frame.id, null));
		}

		private void Publish(AssetEvent e) {
			try {
				_emit?.Invoke(e);
				OnEvent.Invoke(e);
			} catch (Exception ex) {
				Logger.LogError(ex, tag: LOG_TAG);
			}
		}
	}

	[Serializable]
	internal sealed class AssetRemovedFrame {
		[JsonProperty("type")]
		public string type;

		[JsonProperty("id")]
		public uint id;
	}

	[Serializable]
	internal sealed class AssetChangedFrame {
		[JsonProperty("type")]
		public string type;

		[JsonProperty("id")]
		public uint id;
	}

	internal sealed class AssetEvent : IAssetEvent {
		public AssetEventKind Kind { get; }
		public string Type { get; }
		public uint Id { get; }
		public string Name { get; }

		public Identifier Identifier
			=> Asset?.Identifier ?? new Identifier(null, Id);

		public IAsset Asset { get; set; }
		public IAssetRelease Release { get; set; }
		public IAssetFile File { get; set; }

		public AssetEvent(AssetEventKind kind, string type, uint id, string name) {
			Kind = kind;
			Type = type;
			Id = id;
			Name = name;
		}
	}
}
