using System.Collections.Generic;
using System.Security.Cryptography.X509Certificates;
using BirdMessenger.Infrastructure;

namespace BirdMessenger
{
    /// <summary>Legacy HTTP header and streaming settings. New uploads use <see cref="TusPatchRequestOption"/>.</summary>
    public class TusRequestOption
    {
        /// <summary>Initializes header storage and the reserved header names.</summary>
        public TusRequestOption()
        {
            HttpHeader = new Dictionary<string, string>();
            TusReservedWords.Add("Upload-Offset".ToLower());
            TusReservedWords.Add("Content-Length".ToLower());
            TusReservedWords.Add("Upload-Length".ToLower());
            TusReservedWords.Add("Upload-Offset".ToLower());
            TusReservedWords.Add("Upload-Metadata".ToLower());
            TusReservedWords.Add("Upload-Defer-Length".ToLower());
            TusReservedWords.Add("Content-Type".ToLower());
            TusReservedWords.Add("Upload-Checksum".ToLower());
            TusReservedWords.Add("Tus-Resumable".ToLower());
            TusReservedWords.Add("Upload-Concat".ToLower());
        }

        /// <summary>Additional request headers. Protocol-reserved names are excluded.</summary>
        public Dictionary<string,string> HttpHeader { get; }

        /// <summary>Indicates whether to use streaming. The default is false.</summary>
        public bool UploadWithStreaming { get; set; }

        internal void Validate()
        {
            if (HttpHeader is not null)
            {
                foreach (var headerKey in HttpHeader.Keys)
                {
                    if (TusReservedWords.Contains(headerKey.ToLower()))
                    {
                        throw new TusException($"HttpHeader can not contain tus Reserved word:{headerKey}");
                    }
                }
            }
        }

        internal readonly HashSet<string> TusReservedWords = new();
    }
    
}