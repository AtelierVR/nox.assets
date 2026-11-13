// Editor-only: starts the tracking of every closed AssetDescriptorHelper<T> subclass. It lives in its
// own non-generic type because [InitializeOnLoadMethod] cannot be late-bound on an open generic type.
#if UNITY_EDITOR
using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Logger = Nox.CCK.Utils.Logger;

namespace Nox.Assets {
	internal static class AssetDescriptorHelperBootstrap {
		private static readonly MethodInfo _startForMethod = typeof(AssetDescriptorHelperBootstrap)
			.GetMethod(nameof(StartFor), BindingFlags.Static | BindingFlags.NonPublic);

		[InitializeOnLoadMethod]
		private static void InitializeAll() {
			foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies()) {
				Type[] types;
				try {
					types = assembly.GetTypes();
				} catch (ReflectionTypeLoadException e) {
					types = e.Types;
				} catch {
					continue;
				}

				foreach (var type in types) {
					var helper = ClosedHelper(type);
					if (helper == null) continue;
					try {
						_startForMethod.MakeGenericMethod(helper.GetGenericArguments()[0]).Invoke(null, null);
					} catch (Exception e) {
						Logger.LogError(e);
					}
				}
			}
		}

		private static void StartFor<T>() where T : MonoBehaviour, IAssetDescriptor
			=> AssetDescriptorHelper<T>.Initialize();

		private static Type ClosedHelper(Type type) {
			if (type == null || type.IsAbstract || type.ContainsGenericParameters)
				return null;

			for (var baseType = type.BaseType; baseType != null; baseType = baseType.BaseType)
				if (baseType.IsGenericType && baseType.GetGenericTypeDefinition() == typeof(AssetDescriptorHelper<>))
					return baseType;

			return null;
		}
	}
}
#endif
