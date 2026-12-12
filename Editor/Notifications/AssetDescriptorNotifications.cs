using System;
using System.Collections.Generic;
using System.Linq;
using Nox.CCK.Utils;
using UnityEditor;
using UnityEngine;

namespace Nox.Assets.Editor {
	/// <summary>
	/// Notifications every asset kind shares: the cameras, the import settings of the meshes and the
	/// missing scripts of a descriptor.
	/// <para>
	/// The checks only need the descriptor <b>root</b> and a name for the asset kind (<c>avatar</c>,
	/// <c>world</c>...), so a mod no longer ships its own copy. The uid is prefixed with that kind
	/// (<c>avatar.cameras</c>, <c>world.cameras</c>...), except the mesh ones which are keyed by the model
	/// GUID: the same model is the same problem, whichever asset references it.
	/// </para>
	/// </summary>
	public static class AssetDescriptorNotifications {
		private const string CameraState            = "cameras";
		private const string MissingComponentsState = "missing_components";
		private const string MeshReadablePrefix     = "mesh.rw.";
		private const string MeshNormalsPrefix      = "mesh.lbsn.";

		private const string CameraKey                  = "assets.notifications.cameras";
		private const string CameraActionKey            = "assets.notifications.cameras.action.untag";
		private const string MissingComponentsKey       = "assets.notifications.missing_components";
		private const string MissingComponentsActionKey = "assets.notifications.missing_components.action.remove";
		private const string MeshReadableKey            = "assets.notifications.mesh_rw";
		private const string MeshReadableActionKey      = "assets.notifications.mesh_rw.action.fix";
		private const string MeshNormalsKey             = "assets.notifications.mesh_lbsn";
		private const string MeshNormalsActionKey       = "assets.notifications.mesh_lbsn.action.fix";

		/// <summary>
		/// Updates every notification of <paramref name="kind"/>. <paramref name="root"/> is read on each
		/// call, including from the actions, so a fix always works on the current descriptor;
		/// <paramref name="findCameras"/> lets an asset kind widen the camera search (a world also scans
		/// the rest of its scene).
		/// </summary>
		public static void Update(string kind, Func<GameObject> root, Func<GameObject, Camera[]> findCameras = null) {
			AssetNotificationHelper.BeginBatch();

			try {
				UpdateCameras(kind, root, findCameras);
				UpdateMissingComponents(kind, root);
				UpdateMeshes(root);
			} finally {
				AssetNotificationHelper.EndBatch();
			}
		}

		/// <summary>Removes the notifications of <paramref name="kind"/>, and the mesh ones that came with it.</summary>
		public static void Clear(string kind) {
			AssetNotificationHelper.BeginBatch();

			try {
				AssetNotificationHelper.Remove(Uid(kind, CameraState));
				AssetNotificationHelper.Remove(Uid(kind, MissingComponentsState));
				ClearMeshes();
			} finally {
				AssetNotificationHelper.EndBatch();
			}
		}

		// --- Cameras -------------------------------------------------------------------------

		private static void UpdateCameras(string kind, Func<GameObject> root, Func<GameObject, Camera[]> findCameras) {
			var uid        = Uid(kind, CameraState);
			var rootObject = root?.Invoke();

			// Only the cameras that still render to the XR eyes or claim the main camera are a problem:
			// demoting them must clear the notification, so they are not counted once neutralized.
			var cameras = rootObject
				? (findCameras ?? DefaultCameras)(rootObject).Where(IsRendering).ToArray()
				: Array.Empty<Camera>();

			if (cameras.Length == 0) {
				AssetNotificationHelper.Remove(uid);
				return;
			}

			Replace(new AssetNotification(
				uid,
				AssetNotificationType.Warning,
				new[] { CameraKey, cameras.Length.ToString(), kind },
				new[] {
					new AssetNotificationAction(
						new[] { CameraActionKey },
						() => {
							DemoteCameras(root?.Invoke(), findCameras);
							UpdateCameras(kind, root, findCameras);
						}
					)
				},
				kind
			));
		}

		private static Camera[] DefaultCameras(GameObject root)
			=> CameraGuard.GetCameras(root);

		/// <summary>
		/// Whether the camera still renders to the XR eyes or claims the main camera tag: the ones
		/// <see cref="CameraGuard.Demote"/> changes, i.e. what the notification is about.
		/// </summary>
		private static bool IsRendering(Camera camera)
			=> camera && (camera.CompareTag("MainCamera") || camera.stereoTargetEye != StereoTargetEyeMask.None);

		/// <summary>Cameras that still render to the XR eyes or tag themselves as the main camera are demoted.</summary>
		private static void DemoteCameras(GameObject root, Func<GameObject, Camera[]> findCameras) {
			if (!root)
				return;

			foreach (var camera in (findCameras ?? DefaultCameras)(root)) {
				if (!IsRendering(camera))
					continue;

				Undo.RecordObject(camera.gameObject, "Untag Cameras");
				Undo.RecordObject(camera, "Untag Cameras");
				CameraGuard.Demote(camera);
				camera.gameObject.MarkDirty();
			}
		}

		// --- Missing components --------------------------------------------------------------

		private static void UpdateMissingComponents(string kind, Func<GameObject> root) {
			var uid = Uid(kind, MissingComponentsState);

			var rootObject = root?.Invoke();
			if (!rootObject) {
				AssetNotificationHelper.Remove(uid);
				return;
			}

			var count = 0;
			foreach (var child in rootObject.GetComponentsInChildren<Transform>(true))
				count += GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(child.gameObject);

			if (count == 0) {
				AssetNotificationHelper.Remove(uid);
				return;
			}

			Replace(new AssetNotification(
				uid,
				AssetNotificationType.Warning,
				new[] { MissingComponentsKey, count.ToString(), kind },
				new[] {
					new AssetNotificationAction(
						new[] { MissingComponentsActionKey },
						() => {
							var current = root?.Invoke();
							if (!current)
								return;

							Undo.RegisterFullObjectHierarchyUndo(current, "Remove Missing Scripts");
							foreach (var child in current.GetComponentsInChildren<Transform>(true))
								GameObjectUtility.RemoveMonoBehavioursWithMissingScript(child.gameObject);

							current.MarkDirty();
							UpdateMissingComponents(kind, root);						}
					)
				}
			));
		}

		// --- Meshes --------------------------------------------------------------------------

		private static void UpdateMeshes(Func<GameObject> root) {
			ClearMeshes();

			var rootObject = root?.Invoke();
			if (!rootObject)
				return;

			// One model may be used by several renderers: its importer is only inspected once.
			var processed = new HashSet<string>();

			foreach (var renderer in rootObject.GetComponentsInChildren<SkinnedMeshRenderer>(true))
				if (renderer.sharedMesh)
					CheckMesh(renderer.sharedMesh, processed, root);

			foreach (var filter in rootObject.GetComponentsInChildren<MeshFilter>(true))
				if (filter.sharedMesh)
					CheckMesh(filter.sharedMesh, processed, root);
		}

		private static void ClearMeshes() {
			AssetNotificationHelper.Remove(MeshReadablePrefix + "*");
			AssetNotificationHelper.Remove(MeshNormalsPrefix + "*");
		}

		private static void CheckMesh(Mesh mesh, HashSet<string> processed, Func<GameObject> root) {
			var path = AssetDatabase.GetAssetPath(mesh);
			if (string.IsNullOrEmpty(path) || AssetImporter.GetAtPath(path) is not ModelImporter importer)
				return;

			var guid = AssetDatabase.AssetPathToGUID(path);
			if (!processed.Add(guid))
				return;

			var meshName = mesh.name;

			if (!importer.isReadable)
				Replace(new AssetNotification(
					MeshReadablePrefix + guid,
					AssetNotificationType.Warning,
					new[] { MeshReadableKey, meshName },
					new[] {
						new AssetNotificationAction(
							new[] { MeshReadableActionKey },
							() => {
								importer.isReadable = true;
								importer.SaveAndReimport();
								UpdateMeshes(root);
							}
						)
					}
				));

			var serialized    = new SerializedObject(importer);
			var legacyNormals = serialized.FindProperty("m_LegacyComputeAllNormalsFromSmoothingGroupsWhenMeshHasBlendShapes");
			if (legacyNormals == null || legacyNormals.boolValue)
				return;

			Replace(new AssetNotification(
				MeshNormalsPrefix + guid,
				AssetNotificationType.Warning,
				new[] { MeshNormalsKey, meshName },
				new[] {
					new AssetNotificationAction(
						new[] { MeshNormalsActionKey },
						() => {
							var current = new SerializedObject(importer);
							var property = current.FindProperty(
								"m_LegacyComputeAllNormalsFromSmoothingGroupsWhenMeshHasBlendShapes"
							);
							if (property == null)
								return;

							property.boolValue = true;
							current.ApplyModifiedProperties();
							importer.SaveAndReimport();
							UpdateMeshes(root);
						}
					)
				}
			));
		}

		/// <summary>
		/// Replaces the entry of the same uid: <see cref="AssetNotificationHelper.Set"/> compares the
		/// instance, so it would stack a new entry on every refresh.
		/// </summary>
		private static void Replace(AssetNotification notification) {
			AssetNotificationHelper.Remove(notification.Uid);
			AssetNotificationHelper.Add(notification);
		}

		private static string Uid(string kind, string state)
			=> $"{kind}.{state}";
	}
}
