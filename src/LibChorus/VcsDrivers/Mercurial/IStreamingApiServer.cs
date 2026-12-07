using System;
using System.IO;

namespace Chorus.VcsDrivers.Mercurial
{
	/// <summary>
	/// An <see cref="IApiServer"/> that can also write a response body to a stream as it arrives, which
	/// <see cref="HgResumeWholeBundleTransport"/> needs to pull a bundle of any size in one request.
	/// </summary>
	public interface IStreamingApiServer : IApiServer
	{
		/// <summary>
		/// As <see cref="IApiServer.Execute(string, HgResumeApiParameters, int)"/>, except that the body of a
		/// 200 OK response is written to <paramref name="bodySink"/> as it arrives instead of being buffered
		/// into <see cref="HgResumeApiResponse.Content"/> (which is left empty). A body of any size can be
		/// received without holding it in memory, and whatever arrived before an interruption stays in the
		/// sink.
		/// <paramref name="onBodyProgress"/>, if given, is called as the body comes in with the bytes received
		/// so far and the body's length (-1 if the server did not say).
		/// <paramref name="secondsBeforeTimeout"/> bounds the wait for the response headers, then each wait
		/// for more body data, so a slow link that is still delivering is never cut off. A timeout returns
		/// null, as with Execute; a connection lost part-way through the body throws HttpRequestException.
		/// Any other status is returned with its body in Content, as with Execute.
		/// </summary>
		HgResumeApiResponse Execute(string method, HgResumeApiParameters request, Stream bodySink,
			Action<long, long> onBodyProgress, int secondsBeforeTimeout);
	}
}
