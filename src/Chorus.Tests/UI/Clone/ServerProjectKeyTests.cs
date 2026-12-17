// Copyright (c) 2026 SIL International
// This software is licensed under the MIT License (http://opensource.org/licenses/MIT)
using System.IO;
using Chorus.UI.Clone;
using NUnit.Framework;

namespace Chorus.Tests.UI.Clone
{
	[TestFixture]
	public class ServerProjectKeyTests
	{
		// Every way Chorus reaches a Language Forge or Lexbox project names the same server project.
		[TestCase("https://hg-public.languageforge.org/nkv-flex")]
		[TestCase("https://hg-private.languageforge.org/nkv-flex")]
		[TestCase("https://resumable.languageforge.org/nkv-flex")]
		[TestCase("https://hg-public.languagedepot.org/nkv-flex")]
		[TestCase("https://user:secret@hg-public.languageforge.org/nkv-flex/")]
		[TestCase("http://HG-PUBLIC.LanguageForge.org/NKV-FLEX")]
		public void For_AddressOfTheSameProject_GivesTheSameKey(string address)
		{
			Assert.That(ServerProjectKey.For(address), Is.EqualTo("languageforge.org/nkv-flex"));
		}

		[TestCase("https://hg-staging.languagedepot.org/nkv-flex", "staging.languageforge.org/nkv-flex")]
		[TestCase("https://resumable-staging.languagedepot.org/nkv-flex", "staging.languageforge.org/nkv-flex")]
		[TestCase("https://hg-public.languageforge.org/rwr-flex", "languageforge.org/rwr-flex")]
		[TestCase("https://example.org/projects/zhire", "example.org/projects/zhire")]
		public void For_OtherServerOrProject_GivesAnotherKey(string address, string expected)
		{
			Assert.That(ServerProjectKey.For(address), Is.EqualTo(expected));
		}

		[TestCase(null)]
		[TestCase("")]
		[TestCase("https://hg-public.languageforge.org/")]
		public void For_NoProject_GivesNoKey(string address)
		{
			Assert.That(ServerProjectKey.For(address), Is.Null);
		}

		[Test]
		public void For_Folder_GivesItsFullPath()
		{
			var folder = Path.Combine(Path.GetTempPath(), "Server", "Zhire");

			Assert.That(ServerProjectKey.For(folder + Path.DirectorySeparatorChar),
				Is.EqualTo(Path.GetFullPath(folder).ToLowerInvariant()));
		}
	}
}
