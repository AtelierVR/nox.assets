using System;
using System.Linq;
using Nox.CCK.Utils;
using UnityEngine;

namespace Nox.Assets {
	/// <summary>
	/// Base of every publishable asset descriptor (world, avatar, portal...): the published identity
	/// (<see cref="Attached"/>), the target platforms and the compile entry point. A descriptor of a mod
	/// only adds what is specific to its asset type.
	/// </summary>
	/// <typeparam name="TModule">Module type the descriptor carries (must implement <see cref="IAssetModule"/>).</typeparam>
	public abstract class AssetDescriptor<TModule> : MonoBehaviour, IAssetDescriptor<TModule> where TModule : IAssetModule {
		public virtual string Kind
			=> null;

		/// <summary>Root GameObject of the descriptor (the prefab root).</summary>
		public GameObject Anchor
			=> gameObject;

		/// <summary>Identifier the asset is published under, or <see cref="Identifier.Invalid"/>.</summary>
		public Identifier Attached {
			get => string.IsNullOrEmpty(attached)
				? Identifier.Invalid
				: Identifier.Parse(attached);
			set {
				#if UNITY_EDITOR
				attached = value.IsValid()
					? value.ToString()
					: null;
				#endif
			}
		}

		[SerializeField]
		private string attached = null;

		/// <summary>Modules attached to the descriptor.</summary>
		public abstract TModule[] Modules { get; set; }

		public TModule[] GetModules()
			=> Modules ?? Array.Empty<TModule>();

		public T[] GetModules<T>() where T : TModule
			=> (Modules ?? Array.Empty<TModule>())
				.OfType<T>()
				.ToArray();

		/// <summary>
		/// Keys (<see cref="Platform.Key"/>) of the target platforms, serialized: one per built and
		/// published variant.
		/// </summary>
		public string[] targets = Array.Empty<string>();

		/// <summary>
		/// Platforms the asset publishes: one variant (build + file) per entry, in the order of
		/// <see cref="PlatformExtensions.All"/>. Empty means the current platform, see <see cref="Compile"/>.
		/// </summary>
		public Platform[] Targets {
			get => (targets ?? Array.Empty<string>())
				.Select(key => key.GetPlatformFromName())
				.Where(platform => platform != Platform.None)
				.Distinct()
				.OrderBy(platform => Array.IndexOf(PlatformExtensions.All, platform))
				.ToArray();
			set {
				#if UNITY_EDITOR
				targets = (value ?? Array.Empty<Platform>())
					.Where(platform => platform != Platform.None)
					.Distinct()
					.OrderBy(platform => Array.IndexOf(PlatformExtensions.All, platform))
					.Select(platform => platform.Key)
					.ToArray();
				#endif
			}
		}

#if UNITY_EDITOR
		public bool isCompiled;

		public virtual int CompileOrder
			=> 9999;

		// ReSharper disable Unity.PerformanceAnalysis
		public virtual void Compile() {
			if (Targets.Length == 0)
				Targets = new[] { PlatformExtensions.CurrentPlatform };

			isCompiled = true;
		}
#endif
	}
}
