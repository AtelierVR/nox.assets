using System.Collections.Generic;
using Nox.CCK.Utils;

namespace Nox.Assets {
	/// <summary>
	/// Shared release-version handling for asset identifiers (<c>?v=3</c>).
	/// <para>
	/// Only <c>0</c> (<see cref="DEFAULT_VERSION"/>) means "no pinned release": the preferred
	/// release given by the asset API (<see cref="IAssetCacheAPI.FetchPreferredRelease"/>) is then
	/// used. Any other value pins a specific release.
	/// </para>
	/// </summary>
	public static class AssetIdentifierExtensions {
		/// <summary>Query key used to pin a release (<c>?v=3</c>).</summary>
		public const string RELEASE_QUERY = "v";

		/// <summary>Query key of the cached bundle hash (<c>?h=sha256-...</c>).</summary>
		public const string HASH_QUERY = "h";

		/// <summary>Version of an identifier that does not pin a release: the preferred one is used.</summary>
		public const uint DEFAULT_VERSION = uint.MinValue;

		/// <summary>
		/// Release pinned by the identifier, or <see cref="DEFAULT_VERSION"/> when no release is
		/// pinned (the preferred one applies). Only <c>0</c> means "auto".
		/// </summary>
		public static uint GetRelease(this Identifier identifier)
			=> identifier.IsValid()
				&& identifier.Query.TryGetValue(RELEASE_QUERY, out var v)
				&& v != null
				&& v.Length > 0
				&& uint.TryParse(v[0], out var release)
				&& !IsPreferredVersion(release)
					? release
					: DEFAULT_VERSION;

		/// <summary>
		/// Whether the identifier does not pin a release, i.e. the preferred (newest) one applies.
		/// </summary>
		public static bool IsPreferredVersion(this Identifier identifier)
			=> IsPreferredVersion(identifier.GetRelease());

		/// <summary>
		/// Whether a raw release number means "no pin" (only <c>0</c> is auto).
		/// </summary>
		public static bool IsPreferredVersion(uint release)
			=> release == DEFAULT_VERSION;

		/// <summary>
		/// Same identifier, pinning <paramref name="release"/>; <see cref="DEFAULT_VERSION"/> removes the pin.
		/// </summary>
		public static Identifier WithRelease(this Identifier identifier, uint release) {
			var query = new Dictionary<string, string[]>(identifier.Query ?? new Dictionary<string, string[]>());

			if (IsPreferredVersion(release))
				query.Remove(RELEASE_QUERY);
			else
				query[RELEASE_QUERY] = new[] { release.ToString() };

			return new Identifier(
				identifier.Type,
				identifier.Id ?? 0u,
				query,
				identifier.Server
			);
		}

		/// <summary>Bundle hash cached for the identifier, or <c>null</c> when it carries none.</summary>
		public static string GetHash(this Identifier identifier)
			=> identifier.IsValid()
				&& identifier.Query.TryGetValue(HASH_QUERY, out var value)
				&& value is { Length: > 0 }
					? value[0]
					: null;

		/// <summary>
		/// Same identifier with its cached bundle hash set; a null or empty hash removes the query.
		/// </summary>
		public static Identifier WithHash(this Identifier identifier, string hash) {
			var query = new Dictionary<string, string[]>(identifier.Query ?? new Dictionary<string, string[]>());

			if (string.IsNullOrEmpty(hash))
				query.Remove(HASH_QUERY);
			else
				query[HASH_QUERY] = new[] { hash };

			return new Identifier(
				identifier.Type,
				identifier.Id ?? 0u,
				query,
				identifier.Server
			);
		}

		/// <summary>
		/// Id to put on the route and the server to call for an asset. With a local server (the one of the current
		/// session) every asset is routed through it, and the id keeps its server only when the asset belongs to
		/// another one. Without a session there is no proxy: the server the asset belongs to is called directly, and
		/// it only knows the short id.
		/// </summary>
		/// <param name="identifier">Asset to reach.</param>
		/// <param name="localServer">Server of the current session, or null/empty when there is none.</param>
		public static (string Id, string Server) Optimize(this Identifier identifier, string localServer) {
			if (string.IsNullOrEmpty(localServer))
				return (identifier.ToShortString(false), identifier.Server);

			return identifier.IsLocal(localServer)
				? (identifier.ToShortString(false), localServer)
				: (identifier.ToShortString(), localServer);
		}
	}
}
