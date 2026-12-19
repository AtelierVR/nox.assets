using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Nox.CCK.Utils;
using Nox.Network.Assets;
using UnityEngine.Events;

namespace Nox.Assets {
	public enum AssetEventKind {
		Created,
		Updated,
		Removed,
		ReleaseCreated,
		ReleaseUpdated,
		FileCreated,
		FileUpdated,
		Changed
	}

	public interface IAssetEvent {
		AssetEventKind Kind { get; }
		string Type { get; }
		uint Id { get; }
		string Name { get; }
		Identifier Identifier { get; }
		IAsset Asset { get; }
		IAssetRelease Release { get; }
		IAssetFile File { get; }
	}

	public interface IAssetEventsAPI {
		UnityEvent<IAssetEvent> OnEvent { get; }

		IReadOnlyCollection<string> Watched { get; }

		void Watch(string type);

		void Unwatch(string type);

		UniTask<IAssetFile> WaitFile(string type, uint fileId, string fileName, TimeSpan timeout, CancellationToken token = default);
	}
}
