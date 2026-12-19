using Nox.CCK.Mods.Cores;
using Nox.CCK.Mods.Events;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Nox.Assets.Editor {
	public static class AssetPlayModeLaunch {
		private static IEditorModCoreAPI _core;
		private static EventSubscription _subscription;

		public static void Initialize(IEditorModCoreAPI api) {
			Dispose();

			_core         = api;
			_subscription = api.EventAPI.Subscribe("mod_can_load", OnCanLoad);
		}

		public static void Dispose() {
			if (_core != null && _subscription != null)
				_core.EventAPI.Unsubscribe(_subscription);

			_subscription = null;
			_core         = null;
		}

		private static void OnCanLoad(EventData data) {
			var descriptor = FindSceneDescriptor();

			if (descriptor == null)
				return;

			var name = descriptor.Anchor
				? descriptor.Anchor.name
				: descriptor.Kind;
			data.Callback(
				false,
				$"Launch the {descriptor.Kind} '{name}' with the loading screen?"
			);
		}

		private static IAssetDescriptor FindSceneDescriptor() {
			var scene = SceneManager.GetActiveScene();

			if (!scene.IsValid() || !scene.isLoaded)
				return null;

			foreach (var root in scene.GetRootGameObjects())
				foreach (var behaviour in root.GetComponentsInChildren<MonoBehaviour>(true))
					if (behaviour is IAssetDescriptor descriptor)
						return descriptor;

			return null;
		}
	}
}
