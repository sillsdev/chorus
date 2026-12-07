using System;

namespace Chorus.VcsDrivers
{
	/// <summary>
	/// How Chorus talks to an HTTP repository. Stored per repository in the [chorus] section of .hg/hgrc
	/// (e.g. <c>transport = resumable</c>), independent of the repository's URL.
	/// </summary>
	public enum HgTransportKind
	{
		/// <summary>Plain Mercurial over HTTP (hgweb).</summary>
		HgWeb,
		/// <summary>The chunked, resumable HgResume API, for low-bandwidth or unreliable connections.</summary>
		Resumable,
		/// <summary>
		/// The HgResume API as with <see cref="Resumable"/>, except that a pull fetches the bundle in as few
		/// requests as the server allows, streamed to disk, rather than in chunks. Still resumable: a lost
		/// connection carries on from the bytes already received. Push is the same as <see cref="Resumable"/>.
		/// </summary>
		ResumableWholeBundle
	}

	internal static class HgTransportKindExtensions
	{
		private const string HgWebValue = "hgweb";
		private const string ResumableValue = "resumable";
		private const string ResumableWholeBundleValue = "resumable-whole-bundle";

		/// <summary>Whether the transport goes through the HgResume API rather than hgweb.</summary>
		public static bool UsesHgResumeApi(this HgTransportKind transport)
		{
			return transport != HgTransportKind.HgWeb;
		}

		public static string ToHgrcValue(this HgTransportKind transport)
		{
			switch (transport)
			{
				case HgTransportKind.HgWeb: return HgWebValue;
				case HgTransportKind.Resumable: return ResumableValue;
				case HgTransportKind.ResumableWholeBundle: return ResumableWholeBundleValue;
				default: throw new ArgumentOutOfRangeException(nameof(transport), transport, null);
			}
		}

		/// <returns>null if the value is missing or not recognized</returns>
		public static HgTransportKind? FromHgrcValue(string value)
		{
			switch (value?.Trim().ToLowerInvariant())
			{
				case HgWebValue: return HgTransportKind.HgWeb;
				case ResumableValue: return HgTransportKind.Resumable;
				case ResumableWholeBundleValue: return HgTransportKind.ResumableWholeBundle;
				default: return null;
			}
		}
	}
}
