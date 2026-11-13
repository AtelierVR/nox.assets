using Nox.CCK.Utils;

namespace Nox.Assets {
	/// <summary>
	/// Interface for publishers or publisher sources holding publish identification properties
	/// (<c>id</c>, <c>server</c>, <c>release</c>).
	/// </summary>
	public interface IPublisher {
		/// <summary>
		/// The attached asset identifier.
		/// </summary>
		Identifier Attached { get; set; }
	}
}
