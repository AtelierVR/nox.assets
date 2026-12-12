using Nox.CCK.Build;
using Nox.CCK.Utils;
using UnityEngine;

namespace Nox.Assets {
	/// <summary>
	/// Common contract for every publishable asset descriptor (world, avatar, portal...).
	/// <para>
	/// A descriptor carries the published identity (<see cref="IPublisher.Attached"/>), the kind of
	/// asset it edits, the target platforms and the modules it owns. The build system turns the
	/// descriptor's GameObject into a prefab AssetBundle, one variant per target platform.
	/// </para>
	/// <para>
	/// <typeparamref name="TModule"/> is covariant: a descriptor of a specific module type is a
	/// <see cref="IAssetDescriptor"/>, which is what consumers that ignore the module type hold.
	/// </para>
	/// </summary>
	/// <typeparam name="TModule">The module type (must implement <see cref="IAssetModule"/>).</typeparam>
	public interface IAssetDescriptor<out TModule> : ICompilable, IPublisher where TModule : IAssetModule {
		/// <summary>Short name of the asset type ("world", "avatar", ...).</summary>
		string Kind => null;

		/// <summary>Root GameObject of the descriptor object (the prefab root).</summary>
		GameObject Anchor { get; }

		/// <summary>Target platforms, one variant per entry.</summary>
		Platform[] Targets { get; set; }

		/// <summary>Modules attached to the descriptor.</summary>
		TModule[] Modules { get; }
	}

	/// <summary>
	/// A publishable asset descriptor, whatever its module type.
	/// </summary>
	public interface IAssetDescriptor : IAssetDescriptor<IAssetModule> {
	}
}
