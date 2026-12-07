using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Web;
using Chorus.Properties;
using Chorus.Utilities;
using Chorus.VcsDrivers;
using Chorus.VcsDrivers.Mercurial;
using L10NSharp;
using Newtonsoft.Json;
using SIL.Code;
using SIL.Progress;

namespace Chorus.Model
{
	public class ServerSettingsModel
	{
		#region static and constant
		private const string LanguageForge = "languageforge.org";
		internal const string ServerEnvVar = "LANGUAGEFORGESERVER";

		/// <remarks>
		/// The leading . (or -) is required because public.languageforge.org (production) must be replaceable by public-qa.languageforge.org (testing).
		/// We join subdomains with hyphens because a service we use (as of 2019) charges exorbitantly for subsubdomains.
		/// </remarks>
		public static string LanguageForgeServer
		{
			get
			{
				var lfServer = Environment.GetEnvironmentVariable(ServerEnvVar);
				return string.IsNullOrEmpty(lfServer) ? $".{LanguageForge}" : lfServer;
			}
		}

		public static bool IsPrivateServer { get; set; }

		private const string EntropyValue = "LAMED videte si est dolor sicut dolor meus";

		internal class Project
		{
			public string Identifier { get; set; }
			public string Name { get; set; }
			public string Repository { get; set; }
			public string Role { get; set; }
		}

		/// <summary>
		/// A transport as offered to the user: hgweb is "High bandwidth", resumable is "Low bandwidth", and
		/// resumable pulling the whole bundle at once is "Fast mode (experimental)".
		/// </summary>
		public class BandwidthItem
		{
			public HgTransportKind Transport { get; }

			internal BandwidthItem(HgTransportKind transport)
			{
				Transport = transport;
			}

			public override string ToString()
			{
				switch (Transport)
				{
					case HgTransportKind.Resumable: return "Low bandwidth";
					case HgTransportKind.ResumableWholeBundle: return "Fast mode (experimental)";
					default: return "High bandwidth";
				}
			}

			public override bool Equals(object other)
			{
				return (other as BandwidthItem)?.Transport == Transport;
			}

			public override int GetHashCode()
			{
				return (int) Transport;
			}
		}

		public static readonly BandwidthItem[] Bandwidths;

		static ServerSettingsModel()
		{
			Bandwidths = new[]
			{
				new BandwidthItem(HgTransportKind.HgWeb), new BandwidthItem(HgTransportKind.Resumable),
				new BandwidthItem(HgTransportKind.ResumableWholeBundle)
			};
		}
		#endregion static and constant

		private string _pathToRepo;

		public ServerSettingsModel()
		{
			Username = Settings.Default.LanguageForgeUser;
			Password = DecryptPassword(Settings.Default.LanguageForgePass);
			RememberPassword = !string.IsNullOrEmpty(Password) || string.IsNullOrEmpty(Username);
		}

		///<summary>
		/// Show settings for an existing project. The project doesn't need to have any
		/// previous chorus activity (e.g. no .hg folder is needed).
		///</summary>
		public virtual void InitFromProjectPath(string path)
		{
			RequireThat.Directory(path).Exists();

			var repo = HgRepository.CreateOrUseExisting(path, new NullProgress());
			_pathToRepo = repo.PathToRepo;

			var address = repo.GetDefaultNetworkAddress<HttpRepositoryPath>();
			if (address != null)
			{
				InitFromUri(address.URI);
				// The address knows the transport saved in hgrc, which InitFromUri can only guess from the URL.
				Bandwidth = new BandwidthItem(address.Transport);
			}

			//otherwise, just leave everything in the default state
		}

		/// <summary>
		/// Points the model at a URL to use exactly as given, guessing the transport from the URL as
		/// <see cref="InitFromUri"/> does. Set <see cref="Bandwidth"/> afterwards to choose the transport explicitly.
		/// </summary>
		public void SetCustomUrl(string url)
		{
			CustomUrl = url;
			IsCustomUrl = true;
			Bandwidth = new BandwidthItem(RepositoryAddress.GuessTransportFromUri(url));
		}

		public virtual void InitFromUri(string url)
		{
			var urlUsername = WebUtility.UrlDecode(UrlHelper.GetUserName(url));
			if (!string.IsNullOrEmpty(urlUsername))
			{
				Username = urlUsername;
				Password = WebUtility.UrlDecode(UrlHelper.GetPassword(url));
			}
			ProjectId = WebUtility.UrlDecode(UrlHelper.GetPathAfterHost(url));
			HasLoggedIn = !string.IsNullOrEmpty(ProjectId);
			Bandwidth = new BandwidthItem(RepositoryAddress.GuessTransportFromUri(url));

			const string languageDepot = "languagedepot.org";
			if (url.Contains(languageDepot))
			{
				url = url.Replace(languageDepot, LanguageForge).Replace("http://", "https://");
			}

			// Lexbox used to need a separate host for the resumable transport. It now serves both transports from
			// one host, so move legacy resumable URLs there; the transport is kept in Bandwidth (and saved separately).
			var legacyResumableHost = $"resumable{LanguageForgeServer}";
			if (UrlHelper.GetHost(url).Equals(legacyResumableHost))
			{
				url = url.Replace(legacyResumableHost, LexboxHost);
			}
			CustomUrl = UrlHelper.StripCredentialsAndQuery(url);
			IsCustomUrl = !UrlHelper.GetHost(url).Equals(Host);
		}

		public string URL
		{
			get
			{
				if (IsCustomUrl)
				{
					return CustomUrl;
				}

				return $"https://{Host}/{WebUtility.UrlEncode(ProjectId)}";
			}
		}

		protected internal string Host => IsCustomUrl ? UrlHelper.GetHost(CustomUrl) : LexboxHost;

		private static string LexboxHost => $"{(IsPrivateServer ? "hg-private" : "hg-public")}{LanguageForgeServer}";


		public bool HaveGoodUrl
		{
			get
			{
				if (IsCustomUrl)
					return true;

				return !string.IsNullOrEmpty(ProjectId) &&
					   !string.IsNullOrEmpty(Username) &&
					   !string.IsNullOrEmpty(Password);
			}
		}

		public bool RememberPassword { get; set; }

		private string _password;
		public string Password
		{
			get { return _password; }
			set
			{
				_password = value;
				UsernameOrPasswordEdited = true;
			}
		}

		private string _username;
		public string Username
		{
			get { return _username; }
			set
			{
				_username = value;
				UsernameOrPasswordEdited = true;
			}
		}

		public bool IsCustomUrl { get; set; }
		public string CustomUrl { get; set; }
		public BandwidthItem Bandwidth { get; set; } = Bandwidths[0];

		/// <summary>
		/// The transport to save with the repository address, for Lexbox and custom URLs alike.
		/// </summary>
		public HgTransportKind Transport => Bandwidth.Transport;
		public string ProjectId { get; set; }
		public List<string> AvailableProjects { get; private set; } = new List<string>();

		/// <summary>
		/// True if the user has logged in since this ServerSettingsModel was created, or has already connected this project to an internet server.
		/// </summary>
		private bool _hasLoggedIn = false;
		public bool HasLoggedIn
		{
			get { return _hasLoggedIn; }
			set
			{
				_hasLoggedIn = value;

				if (_hasLoggedIn)
					UsernameOrPasswordEdited = false;
			}
		}

		/// <summary>
		/// User can log in if:
		/// Username and Password are not empty
		/// AND
		/// User has not logged in OR they have logged in but have made addition
		/// edits to either the username or password.
		/// </summary>
		public bool CanLogIn
		{
			get
			{
				return !string.IsNullOrEmpty(Username) &&
					   !string.IsNullOrEmpty(Password) &&
						(!HasLoggedIn || UsernameOrPasswordEdited);
			}
		}

		/// <summary>
		/// True if the username or password value has been edited since the
		/// last log in.
		/// </summary>
		private bool UsernameOrPasswordEdited { get; set; }

		/// <summary>
		/// Save only the settings that the user has modified.
		/// If the user has not logged in to select a project ID, don't save a bare URL to hgrc (LT-21462)
		/// </summary>
		public void SaveSettingsThatMakeSense()
		{
			if (HasLoggedIn || IsCustomUrl)
			{
				SaveSettings();
			}
			else
			{
				SaveUserSettings();
			}
		}

		/// <summary>
		/// Save the settings in the folder's .hg, creating the folder and settings if necessary.
		/// This is only available if you previously called InitFromProjectPath().  It isn't used
		/// in the GetCloneFromInternet scenario.
		/// </summary>
		public void SaveSettings()
		{
			if(string.IsNullOrEmpty(_pathToRepo))
			{
				throw new ArgumentException("SaveSettings() works only if you InitFromProjectPath()");
			}

			var repo = HgRepository.CreateOrUseExisting(_pathToRepo, new NullProgress());

			// Use safer SetTheOnlyAddressOfThisType method, as it won't clobber a shared network setting, if that was the clone source.
			repo.SetTheOnlyAddressOfThisType(CreateRepositoryAddress(AliasName));
			repo.SetTransport(Transport);

			SaveUserSettings();
		}

		protected RepositoryAddress CreateRepositoryAddress(string name)
		{
			return new HttpRepositoryPath(name, URL, false, Transport);
		}

		public void SaveUserSettings()
		{
			Settings.Default.LanguageForgeUser = Username;
			Settings.Default.LanguageForgePass = RememberPassword ? EncryptPassword(Password) : null;
			PasswordForSession = Password;
			Settings.Default.Save();
		}

		public void LogIn(out string error)
		{
			try
			{
				var response = LogIn();
				var content = Encoding.UTF8.GetString(WebResponseHelper.ReadResponseContent(response, 300));
				HasLoggedIn = true;
				error = null;
				PasswordForSession = Password;
				// NB: I (Hasso) am tempted here to SaveUserSettings(); however,
				//  - if a user edits the settings for an already-received project, then clicks cancel,
				//		the user would expect all changes to be undone, and
				//  - if a user logs in to get a project from a colleague, the user is likely to click Download, which will save credentials.

				// Do this last so the user is "logged in" even if JSON parsing crashes
				PopulateAvailableProjects(content);
			}
			catch (WebException e)
			{
				HasLoggedIn = false;
				switch ((e.Response as HttpWebResponse)?.StatusCode)
				{
					case HttpStatusCode.NotFound:
					case HttpStatusCode.Forbidden:
						error = LocalizationManager.GetString("ServerSettings.LogIn.BadUserOrPass", "Incorrect username or password");
						if (IsPrivateServer)
						{
							HasLoggedIn = true;
							error = LocalizationManager.GetString("ServerSettings.PossibleErrorPrivateServer",
								"Your projects on the private server could not be listed, but you may still be able to download them.");
						}
						break;
					default:
						error = e.Message;
						break;
				}
			}
			catch (JsonReaderException)
			{
				error = LocalizationManager.GetString("ServerSettings.ErrorListingProjects",
					"Your username and password are correct, but there was an error listing your projects. You can still try to download your project.");
			}
		}

		private WebResponse LogIn()
		{
			var privateQuery = IsPrivateServer ? "?private=true" : string.Empty;
			var request = WebRequest.Create($"https://admin{LanguageForgeServer}/api/user/{Username}/projects{privateQuery}");
			request.Method = "POST";
			var passwordBytes = Encoding.UTF8.GetBytes($"password={HttpUtility.UrlEncode(Password)}");
			request.ContentType = "application/x-www-form-urlencoded";
			request.ContentLength = passwordBytes.Length;
			var passwordStream = request.GetRequestStream();
			passwordStream.Write(passwordBytes, 0, passwordBytes.Length);
			passwordStream.Close();
			return request.GetResponse();
		}

		internal void PopulateAvailableProjects(string projectsJSON)
		{
			var projects = JsonConvert.DeserializeObject<List<Project>>(projectsJSON) ?? new List<Project>();
			AvailableProjects = projects.Select(p => p.Identifier).ToList();
			AvailableProjects.Sort();
		}

		public string AliasName
		{
			get
			{
				if (IsCustomUrl)
				{
					Uri uri;
					if (Uri.TryCreate(URL, UriKind.Absolute, out uri) && !string.IsNullOrEmpty(uri.Host))
						return uri.Host;
					return "custom";
				}

				return "Lexbox";
			}
		}

		internal static string EncryptPassword(string encryptMe)
		{
			if (string.IsNullOrEmpty(encryptMe))
				return encryptMe;

#if !NETFRAMEWORK
			if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
				return null;
#endif

			try
			{
				var encryptedData = ProtectedData.Protect(Encoding.Unicode.GetBytes(encryptMe),
					Encoding.Unicode.GetBytes(EntropyValue), DataProtectionScope.CurrentUser);
				return Convert.ToBase64String(encryptedData);
			}
			catch (CryptographicException)
			{
				// Protect can fail if the DPAPI subsystem is broken; treat as RememberPassword=false
				// rather than crashing the save operation.
				return null;
			}
		}

		internal static string DecryptPassword(string decryptMe)
		{
			if (string.IsNullOrEmpty(decryptMe))
				return decryptMe;

#if !NETFRAMEWORK
			if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
				return null;
#endif

			try
			{
				var decryptedData = ProtectedData.Unprotect(Convert.FromBase64String(decryptMe),
					Encoding.Unicode.GetBytes(EntropyValue), DataProtectionScope.CurrentUser);
				return Encoding.Unicode.GetString(decryptedData);
			}
			catch (CryptographicException)
			{
				// Unprotect can fail if the data was encrypted by a different Windows user
				// account or after an OS reinstall.
				return null;
			}
			catch (FormatException)
			{
				// Convert.FromBase64String throws if the stored value is not valid Base64
				// (e.g. manual settings file corruption).
				return null;
			}
		}

		/// <summary>
		/// URL-encoded password to use for the current Send and Receive session. <see cref="PasswordForSession"/>
		/// </summary>
		/// <remarks>
		/// UrlEncode encodes spaces as "+" and "+" as "%2b". Lexbox fails to decode plus-encoded spaces. Encode spaces as "%20"
		/// </remarks>
		public static string EncodedPasswordForSession => WebUtility.UrlEncode(PasswordForSession)?.Replace("+", "%20");

		/// <summary>
		/// URL-encoded Lexbox username
		/// </summary>
		public static string EncodedLanguageForgeUser => WebUtility.UrlEncode(Settings.Default.LanguageForgeUser);

		private static string _passwordForSession;

		/// <summary>
		/// The password to use for the current Send and Receive session. Default is the saved password, but it
		/// can be overridden for the current session by setting this property. For example, if the user chooses
		/// not to save the password, it should cached here so the user has to enter the correct password only once.
		/// See https://jira.sil.org/browse/LT-20549
		/// </summary>
		public static string PasswordForSession
		{
			internal get { return _passwordForSession ?? DecryptPassword(Settings.Default.LanguageForgePass); }
			set { _passwordForSession = value; }
		}

		/// <remarks>
		/// DO NOT USE. Internal for unit tests.
		/// </remarks>>
		internal const string PasswordAsterisks = "********";

		/// <summary>
		/// Removes the password from any URLs to be logged or otherwise displayed to the user, replacing it with asterisks.
		/// </summary>
		/// <param name="clearString">Any string containing a URL with the <see cref="PasswordForSession"/> in clear text.</param>
		internal static string RemovePasswordForLog(string clearString)
		{
			return clearString?.Replace($":{EncodedPasswordForSession}@", $":{PasswordAsterisks}@");
		}

		/// <summary>
		/// Use this to make use of, say, the contents of the clipboard (if it looks like a url)
		/// </summary>
		public void SetUrlToUseIfSettingsAreEmpty(string url)
		{
			if (!HaveGoodUrl)
			{
				InitFromUri(url);
			}
		}
	}
}