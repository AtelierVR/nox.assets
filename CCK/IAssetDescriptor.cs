using Nox.CCK.Build;
using Nox.CCK.Utils;
using UnityEngine;

namespace Nox.Assets {
	/// <summary>
	/// Common contract for every publishable asset descriptor (world, avatar, portal...).
	/// <para>
	/// A descriptor carries the published identity (<see cref="IPublisher.Attached"/>) and the target
	/// platforms. The build system turns the descriptor's GameObject into a prefab AssetBundle, one
	/// variant per target platform.
	/// </para>
	/// </summary>
	/// <typeparam name="TModule">The module type (must implement <see cref="IAssetModule"/>).</typeparam>
	public interface IAssetDescriptor<TModule> : ICompilable, IPublisher where TModule : IAssetModule {
		/// <summary>Root GameObject of the descriptor object (the prefab root).</summary>
		GameObject Anchor { get; }

		/// <summary>Target platforms, one variant per entry.</summary>
		Platform[] Targets { get; set; }

		/// <summary>Modules attached to the descriptor.</summary>
		TModule[] Modules { get; set; }
	}

	/// <summary>
	/// Non-generic version of <see cref="IAssetDescriptor{TModule}"/> using object modules.
	/// </summary>
	public interface IAssetDescriptor : IAssetDescriptor<IAssetModule> {
	}
}
