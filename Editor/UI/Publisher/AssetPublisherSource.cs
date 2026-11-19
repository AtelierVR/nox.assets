using System;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using Nox.CCK.Convertors;
using Nox.CCK.Network.Assets;
using Nox.CCK.Utils;
using Nox.Network.Assets;
using UnityEngine.Events;

namespace Nox.Assets.Editor {
	/// <summary>
	/// Everything the generic publisher needs to know about one asset type. A mod only provides this
	/// class — its "instructions" — plus the build itself; the panel, the form, the uploads and the
	/// version policy come from <c>nox.assets</c>.
	/// </summary>
	public abstract class AssetPublisherSource {
		// --- identity ---------------------------------------------------------------------------

		/// <summary>Identifier used for the persisted UI state and the foldout ids (<c>world</c>...).</summary>
		public abstract string Panel { get; }

		/// <summary>Human name used in the section titles.</summary>
		public abstract string Label { get; }

		/// <summary>Path of the editor panel (<c>["world", "publisher"]</c>).</summary>
		public abstract string[] Path { get; }

		/// <summary>Title of the editor tab.</summary>
		public abstract string Title { get; }

		/// <summary>Type of the descriptor selected in the panel (drives the <c>ObjectField</c>).</summary>
		public abstract Type DescriptorType { get; }

		/// <summary>Toolbar options of the panel (e.g. « Builder »), empty by default.</summary>
		public virtual Nox.Editor.Panel.IToolOption[] Options(Nox.Editor.Panel.IWindow window)
			=> Array.Empty<Nox.Editor.Panel.IToolOption>();

		// --- selection --------------------------------------------------------------------------

		/// <summary>Descriptor/object currently edited (the <c>ObjectField</c> of the panel).</summary>
		public abstract UnityEngine.Object Selection { get; set; }

		/// <summary>
		/// Raised when the descriptor was picked outside the panel (the helper of the asset type tracked
		/// it: another scene opened, a descriptor selected in the hierarchy).
		/// </summary>
		public readonly UnityEvent<UnityEngine.Object> SelectionChanged = new();

		/// <summary>Reports a selection the panel did not make itself.</summary>
		protected void RaiseSelectionChanged(UnityEngine.Object selection)
			=> SelectionChanged.Invoke(selection);

		/// <summary>Compatible objects offered by the searchable selector.</summary>
		public virtual UnityEngine.Object[] Candidates()
			=> Array.Empty<UnityEngine.Object>();

		/// <summary>Text shown for an object in the selector popup.</summary>
		public virtual string Describe(UnityEngine.Object candidate)
			=> candidate ? candidate.name : "(none)";

		// --- attached asset ---------------------------------------------------------------------

		/// <summary>Asset currently attached, or <c>null</c>.</summary>
		public IAsset Attached { get; protected set; }

		/// <summary>Title/description last read from the node (shown in the form).</summary>
		public string AttachedTitle { get; protected set; }

		public string AttachedDescription { get; protected set; }

		/// <summary>Collection served by the node.</summary>
		public abstract AssetEndpoint Endpoint { get; }

		/// <summary>Server of the attached asset, or the current user's server.</summary>
		public virtual string Server
			=> Attached?.Server;

		/// <summary>Reference published: the numeric id of the attached asset.</summary>
		public virtual string AssetRef
			=> Attached?.Id.ToString();

		/// <summary>Release to publish; written back to the descriptor by the implementation.</summary>
		public abstract uint Release { get; set; }

		/// <summary>Platforms to build and publish; written back to the descriptor by the implementation.</summary>
		public virtual Platform[] Platforms {
			get => Array.Empty<Platform>();
			set { }
		}

		/// <summary>Raised when <see cref="Attached"/> changed, so the form refreshes itself.</summary>
		public readonly UnityEvent<IAsset> AttachedChanged = new();

		/// <summary>Fetches (or creates) the asset with <paramref name="id"/> and attaches it.</summary>
		public abstract UniTask<IAsset> AttachAsync(uint id);

		/// <summary>
		/// Attaches the asset already stored on the descriptor (<see cref="IPublisher.Attached"/>) without asking the user:
		/// a descriptor that was published before reopens with its asset attached. Returns <c>true</c>
		/// when something was attached; failures stay silent (the attach form is then shown).
		/// </summary>
		public virtual UniTask<bool> TryAutoAttachAsync()
			=> UniTask.FromResult(false);

		/// <summary>Forgets the attached asset when the selection changed.</summary>
		public void ResetAttached()
			=> SetAttached(null);

		/// <summary>Pushes the edited title/description to the node.</summary>
		public abstract UniTask<bool> UpdateAsync(string title, string description);

		/// <summary>Forgets the attached asset.</summary>
		public abstract void Detach();

		/// <summary>Stores the attached asset and notifies the form.</summary>
		protected void SetAttached(IAsset asset) {
			Attached            = asset;
			AttachedTitle       = asset?.Title?.Resolve() ?? string.Empty;
			AttachedDescription = asset?.Description?.Resolve() ?? string.Empty;

			AttachedChanged.Invoke(asset);
		}

		/// <summary>Re-reads the attached asset (after an update) and notifies the form.</summary>
		public async UniTask RefreshAsync() {
			var assets = Editor.Pipeline;

			if (assets == null || Attached == null || string.IsNullOrEmpty(Server))
				return;

			var asset = await assets.Fetch(Server, Endpoint, AssetRef);

			if (asset != null)
				SetAttached(asset);
		}

		// --- publish ----------------------------------------------------------------------------

		/// <summary>Builds the variants (the only part that stays specific to the asset type).</summary>
		public abstract IAssetBuilder Builder { get; }

		/// <summary>Mod rules added to the pipeline.</summary>
		public abstract AssetPublishConstraints Constraints { get; }

		/// <summary>State handed to the builder (usually the descriptor).</summary>
		public virtual object State
			=> Selection;

		/// <summary>Extra information rows (world capacity, viseme count...).</summary>
		public virtual AssetInfoEntry[] Info
			=> Array.Empty<AssetInfoEntry>();

		// --- releases ---------------------------------------------------------------------------

		/// <summary>
		/// Release note (<c>changelog</c>) of the version about to be published. Persisted in the editor
		/// configuration, so it survives a domain reload.
		/// </summary>
		public string ReleaseNote {
			get => AssetPublishSettings.Get(Panel, "release_note", string.Empty);
			set => AssetPublishSettings.Set(Panel, "release_note", value ?? string.Empty);
		}

		/// <summary>
		/// Title (<c>title</c>) of the release about to be published, persisted the same way. Empty keeps
		/// the title the asset already has: nothing is sent in that case.
		/// </summary>
		public string ReleaseTitle {
			get => AssetPublishSettings.Get(Panel, "release_title", string.Empty);
			set => AssetPublishSettings.Set(Panel, "release_title", value ?? string.Empty);
		}

		/// <summary>
		/// Channel (<c>stable</c>, <c>candidate</c>, <c>nightly</c>) of the release about to be published,
		/// persisted the same way.
		/// </summary>
		public AssetChannel ReleaseChannel {
			get => AssetPublishSettings.Get(Panel, "release_channel", AssetChannel.Stable);
			set => AssetPublishSettings.Set(Panel, "release_channel", value);
		}

		/// <summary>
		/// Name (<c>name</c>) of the release about to be published — what the form shows, and what a rename
		/// sends (<c>PATCH .../releases/{release}</c>). Persisted the same way; empty names the release after
		/// <see cref="Release"/>.
		/// </summary>
		public string ReleaseName {
			get => AssetPublishSettings.Get(Panel, "release_name", string.Empty);
			set => AssetPublishSettings.Set(Panel, "release_name", value ?? string.Empty);
		}

		/// <summary>Name the release is named with when it is created or renamed: the typed one, else the release number.</summary>
		public string CurrentReleaseName
			=> string.IsNullOrWhiteSpace(ReleaseName)
				? Release.ToString()
				: ReleaseName.Trim();

		/// <summary>
		/// Numeric id (<c>id</c>) a new release is created with, as typed in the form. Persisted the same way;
		/// empty lets the node assign the next free one.
		/// </summary>
		public string ReleaseId {
			get => AssetPublishSettings.Get(Panel, "release_id", string.Empty);
			set => AssetPublishSettings.Set(Panel, "release_id", value ?? string.Empty);
		}

		/// <summary>Numeric id a new release is created with, or <c>0</c> to let the node assign one.</summary>
		public uint CurrentReleaseId
			=> uint.TryParse(ReleaseId, out var id) ? id : 0u;

		/// <summary>Release named <see cref="CurrentReleaseName"/>, or <c>null</c> when it does not exist yet.</summary>
		public async UniTask<IAssetRelease> FetchCurrentReleaseAsync(CancellationToken token = default) {
			var assets = Editor.Pipeline;

			if (assets == null || string.IsNullOrEmpty(Server) || string.IsNullOrEmpty(AssetRef))
				return null;

			return await assets.FetchRelease(Server, Endpoint, AssetRef, CurrentReleaseName, true, token);
		}

		/// <summary>
		/// Applies the given name, title, note and channel to the release of the current release number. The
		/// release is read by its name, then patched by its id, so renaming it never looks up a name that does
		/// not exist yet.
		/// </summary>
		public async UniTask<bool> SaveReleaseAsync(
			string        title,
			string        note,
			AssetChannel  channel,
			CancellationToken token = default
		) {
			var assets = Editor.Pipeline;

			if (assets == null || string.IsNullOrEmpty(Server) || string.IsNullOrEmpty(AssetRef))
				return false;

			var current = await assets.FetchRelease(Server, Endpoint, AssetRef, CurrentReleaseName, true, token);

			if (current == null || current.Id == 0)
				return false;

			var request = new AssetReleaseRequest {
				Name      = CurrentReleaseName,
				Changelog = (note ?? string.Empty).ToTranslated(),
				Channel   = channel
			};

			// An empty title is not sent: the field would clear the stored one instead of leaving it.
			if (!string.IsNullOrWhiteSpace(title))
				request.Title = title.ToTranslated();

			var release = await assets.UpdateRelease(
				Server,
				Endpoint,
				AssetRef,
				current.Id,
				request,
				token
			);



			if (release == null)
				return false;

			ReleaseName = release.Name ?? string.Empty;

			return true;
		}

		/// <summary>
		/// Releases the asset already carries, newest first (<c>GET .../releases</c>), matching
		/// <paramref name="query"/> when one is typed. Every status is asked for, so a release left queued by
		/// an interrupted publish still shows up.
		/// </summary>
		public async UniTask<IAssetRelease[]> FetchReleasesAsync(string query = null, CancellationToken token = default) {
			var assets = Editor.Pipeline;

			if (assets == null || string.IsNullOrEmpty(Server) || string.IsNullOrEmpty(AssetRef))
				return Array.Empty<IAssetRelease>();

			var releases = await assets.FetchReleases(Server, Endpoint, AssetRef, query, new[] { "all" }, token);

			return releases is not { Length: > 0 }
				? Array.Empty<IAssetRelease>()
				: releases.Where(release => release != null).OrderByDescending(release => release.Id).ToArray();
		}

		/// <summary>Extra sections (foldouts) of the form.</summary>
		public virtual AssetPublisherSection[] Sections
			=> Array.Empty<AssetPublisherSection>();

		/// <summary>Called by the panel when the editor initializes, before any UI is built.</summary>
		public virtual void Initialize(Nox.CCK.Mods.Cores.IEditorModCoreAPI api) { }

		/// <summary>Called when the auto-increment changed the release.</summary>
		public virtual void OnVersionResolved(uint version) { }

		/// <summary>Called once the release is published, so the mod refreshes its own state.</summary>
		public virtual void OnPublished(AssetPublishResult result) { }
	}
}
