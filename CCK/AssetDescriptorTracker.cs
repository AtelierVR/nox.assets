#if UNITY_EDITOR
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;

namespace Nox.Assets {
	public static class AssetDescriptorTracker {
		public static IAssetDescriptor<IAssetModule> Current { get; private set; }

		public static readonly UnityEvent<IAssetDescriptor<IAssetModule>> OnSelected = new();

		private static bool _tracking;
		private static bool _deferred;

		[InitializeOnLoadMethod]
		private static void Initialize() {
			if (_tracking)
				return;

			_tracking = true;
			Selection.selectionChanged += OnSelectionChanged;
			EditorApplication.hierarchyChanged += Find;
			EditorSceneManager.sceneOpened += (_, _) => DeferredFind();
			EditorSceneManager.activeSceneChangedInEditMode += (_, _) => DeferredFind();
			Find();
		}

		public static void ForceFind()
			=> Find();

		private static void DeferredFind() {
			if (_deferred)
				return;

			_deferred = true;
			EditorApplication.delayCall += () => {
				_deferred = false;
				Find();
			};
		}

		public static void Find() {
			try {
				if (IsAlive(Current))
					return;

				var descriptor = UnityEngine.Object.FindObjectsByType<MonoBehaviour>(
					FindObjectsInactive.Exclude,
					FindObjectsSortMode.None)
						.Select(behaviour => behaviour as IAssetDescriptor<IAssetModule>)
						.FirstOrDefault(candidate => IsAlive(candidate));

				SetCurrent(descriptor);
			} catch {
				SetCurrent(null);
			}
		}

		private static void OnSelectionChanged() {
			var selected = Selection.activeGameObject;
			if (selected == null)
				return;

			var descriptor = selected.GetComponentsInParent<MonoBehaviour>(true)
				.Select(behaviour => behaviour as IAssetDescriptor<IAssetModule>)
				.FirstOrDefault(candidate => candidate != null);

			if (descriptor != null && !Equals(descriptor, Current))
				SetCurrent(descriptor);
		}

		private static void SetCurrent(IAssetDescriptor<IAssetModule> descriptor) {
			if (Equals(descriptor, Current))
				return;

			Current = descriptor;
			OnSelected.Invoke(descriptor);
		}

		private static bool IsAlive(IAssetDescriptor<IAssetModule> descriptor)
			=> descriptor is MonoBehaviour behaviour
				&& behaviour
				&& behaviour.gameObject.activeInHierarchy;
	}
}
#endif
