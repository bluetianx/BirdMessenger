#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using BirdMessenger.Events;
using BirdMessenger.Infrastructure;

namespace BirdMessenger;

/// <summary>Common request settings for tus operations and HTTP downloads.</summary>
public abstract class TusRequestOptionBase
{
    /// <summary>Initializes the request with an empty collection of custom headers.</summary>
    public TusRequestOptionBase()
    {
        HttpHeaders = new Dictionary<string, string>();
    }

    /// <summary>
    /// An optional callback awaited before sending each request, including the HEAD request that precedes an
    /// upload.
    /// </summary>
    public Func<PreSendRequestEvent,Task>? OnPreSendRequestAsync { get; set; }

    /// <summary>Extra headers such as authorization. Names reserved by the tus protocol are rejected.</summary>
    public Dictionary<string,string> HttpHeaders { get; }

    internal readonly TusVersion TusVersion = TusVersion.V1_0_0;

    internal void AddCustomHttpHeaders(HttpRequestMessage httpRequestMessage)
    {
        ValidateHttpHeaders();

        if (HttpHeaders is not null && HttpHeaders.Any())
        {
            foreach (var key in HttpHeaders.Keys)
            {
                httpRequestMessage.Headers.Add(key,HttpHeaders[key]);
            }
        }
    }


    private void ValidateHttpHeaders()
    {
        if (HttpHeaders is not null)
        {
            foreach (var headerKey in HttpHeaders.Keys)
            {
                if (TusHeaders.IsReserved(headerKey))
                {
                    throw new TusException($"HttpHeader can not contain tus Reserved word: {headerKey}");
                }
            }
        }
    }

}
