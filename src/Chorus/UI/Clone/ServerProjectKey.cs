// Copyright (c) 2026 SIL International
// This software is licensed under the MIT License (http://opensource.org/licenses/MIT)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Chorus.VcsDrivers.Mercurial;
using SIL.Progress;

namespace Chorus.UI.Clone
{
	/// <summary>
	/// Names the server project an address points at, so that two addresses for the same project
	/// compare equal: the host names Language Forge and Lexbox use for one project (hg-public,
	/// hg-private, resumable, and the older languagedepot.org) all name the same server, any
	/// credentials are ignored, and the project code is compared without regard to case. A copy
	/// whose history differs from the server's but whose hgrc names the same server project is
	/// usually a copy from before the project was reset on the server.
	/// </summary>
	internal static class ServerProjectKey
	{
		private static readonly string[] TransportPrefixes = { "hg-public", "hg-private", "resumable", "hg" };

		/// <summary>
		/// The key for <paramref name="address"/>: for a web address, the server's name and the
		/// project code; for a folder, its full path. Null when the address names no project.
		/// </summary>
		internal static string For(string address)
		{
			if (string.IsNullOrWhiteSpace(address))
				return null;
			if (Uri.TryCreate(address, UriKind.Absolute, out var uri)
				&& (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
			{
				var project = Uri.UnescapeDataString(uri.AbsolutePath).Trim('/');
				return project.Length == 0 ? null : ServerName(uri.Host) + "/" + project.ToLowerInvariant();
			}
			try
			{
				return Path.GetFullPath(address)
					.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToLowerInvariant();
			}
			catch (Exception error) when (error is ArgumentException || error is NotSupportedException || error is PathTooLongException)
			{
				return null;
			}
		}

		/// <summary>
		/// The server's name without the part that only chooses how to reach it: hg-public.languageforge.org,
		/// resumable.languageforge.org and hg-public.languagedepot.org are all languageforge.org, and
		/// hg-staging.languagedepot.org and resumable-staging.languagedepot.org are both staging.languageforge.org.
		/// </summary>
		internal static string ServerName(string host)
		{
			host = host.ToLowerInvariant();
			var firstDot = host.IndexOf('.');
			if (firstDot <= 0)
				return host;
			var first = host.Substring(0, firstDot);
			var domain = host.Substring(firstDot + 1);
			// Chorus already treats languagedepot.org addresses as languageforge.org (ServerSettingsModel.InitFromUri).
			if (domain == "languagedepot.org")
				domain = "languageforge.org";
			foreach (var prefix in TransportPrefixes)
			{
				if (first != prefix && !first.StartsWith(prefix + "-", StringComparison.Ordinal))
					continue;
				var environment = first.Substring(prefix.Length).TrimStart('-');
				return environment.Length == 0 ? domain : environment + "." + domain;
			}
			return first + "." + domain;
		}

		/// <summary>The keys of the server projects named in <paramref name="repositoryFolder"/>'s hgrc.</summary>
		internal static HashSet<string> ForRepository(string repositoryFolder)
		{
			var keys = new HashSet<string>();
			try
			{
				foreach (var address in new HgRepository(repositoryFolder, new NullProgress()).GetRepositoryPathsInHgrc())
				{
					var key = For(address.URI);
					if (key != null)
						keys.Add(key);
				}
			}
			catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is ApplicationException)
			{
				// An unreadable hgrc names no server project.
			}
			return keys;
		}

		/// <summary>
		/// The copies in <paramref name="existingCopies"/> whose history is not <paramref name="identifier"/>
		/// but whose hgrc names one of <paramref name="serverProjects"/>: copies of the same server
		/// project from before it was given new history.
		/// </summary>
		internal static List<string> CopiesFromBeforeReset(Dictionary<string, List<string>> existingCopies,
			string identifier, ICollection<string> serverProjects)
		{
			if (existingCopies == null || serverProjects.Count == 0)
				return new List<string>();
			return existingCopies
				.Where(entry => entry.Key != identifier)
				.SelectMany(entry => entry.Value)
				.Where(copy => ForRepository(copy).Overlaps(serverProjects))
				.ToList();
		}
	}
}
