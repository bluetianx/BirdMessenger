using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BirdMessenger.Events;
using BirdMessenger.Infrastructure;
using BirdMessenger.Internal;

namespace BirdMessenger;

/// <summary>Sends tus upload requests and downloads HTTP resources with an existing HTTP client.</summary>
public static class HttpClientExtension
{
    /// <summary>Creates a tus upload resource with a POST request.</summary>
    /// <param name="httpClient">The HTTP client used to send the request.</param>
    /// <param name="reqOption">The creation endpoint, file metadata and upload length or deferred-length flag.</param>
    /// <param name="ct">A token that requests cancellation of the operation.</param>
    /// <returns>The upload URL to use for subsequent HEAD, PATCH and DELETE requests.</returns>
    /// <exception cref="ArgumentException">The options or endpoint are missing, the length is negative, or a positive length is marked as deferred.</exception>
    /// <exception cref="Infrastructure.TusException">The server rejected creation or returned an invalid upload location or protocol header.</exception>
    /// <exception cref="OperationCanceledException">The request was canceled.</exception>
    public static async Task<TusCreateResponse> TusCreateAsync(this HttpClient httpClient,TusCreateRequestOption reqOption,
        CancellationToken ct = default)
    {
        if (reqOption is null)
        {
            throw new ArgumentException("tusCreateRequestOption is null");
        }

        if (reqOption.Endpoint is null)
        {
            throw new ArgumentException("Endpoint is null");
        }

        var endpoint = reqOption.Endpoint;
        
        if (reqOption.IsUploadDeferLength && reqOption.UploadLength > 0)
        {
            throw new ArgumentException($"IsUploadDeferLength:[{reqOption.IsUploadDeferLength}] can not set true if UploadLength:[{reqOption.UploadLength}] is greater than zero");
        }
        if (!reqOption.IsUploadDeferLength && reqOption.UploadLength < 0)
        {
            throw new ArgumentException($"IsUploadDeferLength:[{reqOption.IsUploadDeferLength}] can not set false if UploadLength:[{reqOption.UploadLength}] is less than zero");
        }

        if (reqOption.UploadLength < 0)
        {
            throw new ArgumentException($"UploadLength:[{reqOption.UploadLength}] MUST be a non-negative integer");
        }
        
        var httpReqMsg = new HttpRequestMessage(HttpMethod.Post, endpoint);
        
        httpReqMsg.Headers.Add(TusHeaders.TusResumable,reqOption.TusVersion.GetEnumDescription());

        if(reqOption.IsUploadDeferLength)
        {
            httpReqMsg.Headers.Add(TusHeaders.UploadDeferLength,"1");
        }
        else
        {
            httpReqMsg.Headers.Add(TusHeaders.UploadLength, reqOption.UploadLength.ToString());
        }

        string uploadMetadata = reqOption.Metadata?.Serialize();
        if (!string.IsNullOrWhiteSpace(uploadMetadata))
        {
            httpReqMsg.Headers.Add(TusHeaders.UploadMetadata, uploadMetadata);
        }
        
        reqOption.AddCustomHttpHeaders(httpReqMsg);
        
        if (reqOption.OnPreSendRequestAsync is not null)
        {
            PreSendRequestEvent preSendRequestEvent = new PreSendRequestEvent(reqOption, httpReqMsg);
            await reqOption.OnPreSendRequestAsync(preSendRequestEvent);
        }
        
        var response = await httpClient.SendAsync(httpReqMsg, ct);
        if (response.StatusCode != HttpStatusCode.Created)
        {
            throw new TusException($"creation response statusCode is {response.StatusCode}",httpReqMsg,response);
        }

        string fileUrlStr = response.GetValueOfHeader(TusHeaders.Location);
        Uri fileUrl = null;
        if (Uri.TryCreate(fileUrlStr, UriKind.RelativeOrAbsolute, out fileUrl))
        {
            if (!fileUrlStr.StartsWith("https://") && !fileUrlStr.StartsWith("http://"))
            {
                fileUrl = new Uri(endpoint, fileUrl);
            }
        }
        else
        {
            throw new TusException("Invalid location header",httpReqMsg,response);
        }

        var tusVersion = response.GetValueOfHeader(TusHeaders.TusResumable).ConvertToTusVersion();

        var tusCreateResponse = new TusCreateResponse()
        {
            FileLocation = fileUrl,
            OriginHttpRequestMessage = httpReqMsg,
            OriginResponseMessage = response,
            TusResumableVersion = tusVersion
        };

        return tusCreateResponse;
    }

    /// <summary>Queries a tus upload to find the next byte the server expects.</summary>
    /// <param name="httpClient">The HTTP client used to send the request.</param>
    /// <param name="reqOption">The upload URL returned by the creation request and any additional headers.</param>
    /// <param name="ct">A token that requests cancellation of the operation.</param>
    /// <returns>The server offset and the declared upload length, or a negative length if unknown.</returns>
    /// <exception cref="ArgumentNullException">The options or upload URL are missing.</exception>
    /// <exception cref="Infrastructure.TusException">The server rejected the HEAD request or omitted a required header.</exception>
    /// <exception cref="OperationCanceledException">The request was canceled.</exception>
    public static async Task<TusHeadResponse> TusHeadAsync(this HttpClient httpClient,
        TusHeadRequestOption reqOption, CancellationToken ct = default)
    {
        if (reqOption is null)
        {
            throw new ArgumentNullException(nameof(reqOption));
        }

        if (reqOption.FileLocation is null)
        {
            throw new ArgumentNullException(nameof(reqOption.FileLocation));
        }
        
        var httpReqMsg = new HttpRequestMessage(HttpMethod.Head, reqOption.FileLocation);
        httpReqMsg.Headers.Add(TusHeaders.TusResumable,reqOption.TusVersion.GetEnumDescription());
        reqOption.AddCustomHttpHeaders(httpReqMsg);
        
        if (reqOption.OnPreSendRequestAsync is not null)
        {
            PreSendRequestEvent preSendRequestEvent = new PreSendRequestEvent(reqOption, httpReqMsg);
            await reqOption.OnPreSendRequestAsync(preSendRequestEvent);
        }
        var response = await httpClient.SendAsync(httpReqMsg, ct);
        if (response.StatusCode != HttpStatusCode.OK &&
            response.StatusCode != HttpStatusCode.NoContent)
        {
            throw new TusException($" head response statusCode is{response.StatusCode.ToString()} ",httpReqMsg,response);
        }
        
        var tusVersion = response.GetValueOfHeader(TusHeaders.TusResumable).ConvertToTusVersion();
        long uploadOffset = long.Parse(response.GetValueOfHeader(TusHeaders.UploadOffset));
        if (!long.TryParse(response.GetValueOfHeaderWithoutException(TusHeaders.UploadLength), out var uploadLength))
        {
            uploadLength = -1;
        }

        var tusResp = new TusHeadResponse
        {
            OriginHttpRequestMessage = httpReqMsg,
            OriginResponseMessage = response,
            TusResumableVersion = tusVersion,
            UploadOffset = uploadOffset,
            UploadLength = uploadLength
        };

        return tusResp;
    }

    private static void ValidateUploadSourceLength(TusHeadResponse head, long? sourceLength)
    {
        if (sourceLength.HasValue && (head.UploadOffset > sourceLength.Value ||
            (head.UploadLength >= 0 && head.UploadLength != sourceLength.Value)))
        {
            throw new TusException("The input length is incompatible with the remote upload.",
                head.OriginHttpRequestMessage, head.OriginResponseMessage);
        }
    }

    private static long ConfirmPatchOffset(HttpRequestMessage request, HttpResponseMessage response, long expected)
    {
        var value = response.GetValueOfHeaderWithoutException(TusHeaders.UploadOffset);
        if (!long.TryParse(value, out var offset) || offset != expected)
            throw new TusException($"Expected Upload-Offset {expected} after PATCH.", request, response);

        return offset;
    }

    private static async Task<TusPatchResponse> TusPatchWithChunkAsync(HttpClient httpClient,TusPatchRequestOption reqOption, CancellationToken ct = default)
    {
        long totalSize = reqOption.Stream.Length;
        long uploadedSize = 0;
        TusPatchResponse tusPatchResponse = new TusPatchResponse();
        HttpRequestMessage httpReqMsg = null;
        HttpResponseMessage response = null;
        try
        {
            var tusHeadRequestOption = new TusHeadRequestOption
            {
                FileLocation = reqOption.FileLocation,
                OnPreSendRequestAsync = reqOption.OnPreSendRequestAsync,
            };
            foreach (var header in reqOption.HttpHeaders)
            {
                tusHeadRequestOption.HttpHeaders.Add(header.Key, header.Value);
            }

            var tusHeadResp = await httpClient.TusHeadAsync(tusHeadRequestOption, ct);
            uploadedSize = tusHeadResp.UploadOffset;
            ValidateUploadSourceLength(tusHeadResp, totalSize);
            if (uploadedSize != reqOption.Stream.Position)
            {
                reqOption.Stream.Seek(uploadedSize, SeekOrigin.Begin);
            }

            var buffer = new byte[reqOption.UploadBufferSize];
            bool declareLength = tusHeadResp.UploadLength < 0;
            while (!ct.IsCancellationRequested)
            {
                if (totalSize == uploadedSize)
                {
                    break;
                }

                var bytesReadCount = await reqOption.Stream.ReadAsync(buffer, 0, buffer.Length, ct);
                if (bytesReadCount == 0)
                    throw new EndOfStreamException("The upload source ended before its declared length.");

                httpReqMsg = new HttpRequestMessage(new HttpMethod("PATCH"), reqOption.FileLocation);
                httpReqMsg.Headers.Add(TusHeaders.TusResumable, reqOption.TusVersion.GetEnumDescription());
                if (declareLength)
                {
                    httpReqMsg.Headers.Add(TusHeaders.UploadLength, totalSize.ToString());
                    declareLength = false;
                }

                httpReqMsg.Headers.Add(TusHeaders.UploadOffset, uploadedSize.ToString());
                reqOption.AddCustomHttpHeaders(httpReqMsg);
                httpReqMsg.Content = new ByteArrayContent(buffer, 0, bytesReadCount);
                httpReqMsg.Content.Headers.Add(TusHeaders.ContentType, TusHeaders.UploadContentTypeValue);

                if (reqOption.OnPreSendRequestAsync is not null)
                {
                    PreSendRequestEvent preSendRequestEvent = new PreSendRequestEvent(reqOption, httpReqMsg);
                    await reqOption.OnPreSendRequestAsync(preSendRequestEvent);
                }

                tusPatchResponse.OriginHttpRequestMessage = httpReqMsg;

                response = await httpClient.SendAsync(httpReqMsg, ct);

                if (response.StatusCode != HttpStatusCode.NoContent)
                {
                    throw new TusException($"patch response statusCode is {response.StatusCode.ToString()}",httpReqMsg,response);
                }

                var tusVersion = response.GetValueOfHeader(TusHeaders.TusResumable).ConvertToTusVersion();
                uploadedSize = ConfirmPatchOffset(httpReqMsg, response, checked(uploadedSize + bytesReadCount));

                tusPatchResponse.TusResumableVersion = tusVersion;

                if (reqOption.OnProgressAsync is not null)
                {
                    UploadProgressEvent uploadProgressEvent = new UploadProgressEvent(reqOption, totalSize)
                    {
                        UploadedSize = uploadedSize
                    };
                    await reqOption.OnProgressAsync(uploadProgressEvent);
                }
            }

            if (totalSize == uploadedSize && !ct.IsCancellationRequested)
            {
                // Empty files and resumes at EOF have no data PATCH to carry the length.
                if (declareLength)
                {
                    response = await SendFinalDeferredLengthPatchAsync(httpClient, reqOption, uploadedSize, ct);
                    httpReqMsg = response.RequestMessage;
                    tusPatchResponse.TusResumableVersion = response.GetValueOfHeader(TusHeaders.TusResumable).ConvertToTusVersion();
                }

                if (reqOption.OnCompletedAsync is not null)
                {
                    UploadCompletedEvent uploadCompletedEvent = new UploadCompletedEvent(reqOption, response);
                    await reqOption.OnCompletedAsync(uploadCompletedEvent);
                }
            }
        }
        catch (TusException tusException)
        {
            httpReqMsg = tusException.OriginHttpRequest;
            response = tusException.OriginHttpResponse;
            if(reqOption.OnFailedAsync is not null)
            {
                UploadExceptionEvent uploadExceptionEvent = new UploadExceptionEvent(reqOption, tusException)
                {
                    OriginHttpRequestMessage = httpReqMsg,
                    OriginResponseMessage = response
                };
                await reqOption.OnFailedAsync(uploadExceptionEvent);
            }
        }
        catch (Exception e)
        {
            if (reqOption.OnFailedAsync is not null)
            {
                UploadExceptionEvent uploadExceptionEvent = new UploadExceptionEvent(reqOption, e)
                {
                    OriginHttpRequestMessage = httpReqMsg,
                    OriginResponseMessage = response
                };
                await reqOption.OnFailedAsync(uploadExceptionEvent);
            }
        }
        tusPatchResponse.OriginHttpRequestMessage = httpReqMsg;
        tusPatchResponse.OriginResponseMessage = response;
        tusPatchResponse.UploadedSize = uploadedSize;

        return tusPatchResponse;
    }

    /// <summary>Continues a tus upload from the server offset using a stream or a sequence of chunks.</summary>
    /// <remarks>
    /// Register <see cref="TusPatchRequestOption.OnFailedAsync"/> to observe transfer failures. A returned
    /// response can describe an incomplete upload.
    /// </remarks>
    /// <param name="httpClient">The HTTP client used to send the request.</param>
    /// <param name="reqOption">The upload URL, input stream, transfer mode and progress or failure callbacks.</param>
    /// <param name="ct">A token that requests cancellation of the operation.</param>
    /// <returns>The reported byte count, which can be partial after an interruption. Use HEAD to verify the server offset.</returns>
    /// <exception cref="ArgumentNullException">The options, upload URL or input stream are missing.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The buffer size must fit a positive Int32 and the transfer mode must be Stream or Chunk.</exception>
    public static async Task<TusPatchResponse> TusPatchAsync(this HttpClient httpClient,TusPatchRequestOption reqOption, CancellationToken ct = default)
    {
        if (reqOption is null)
        {
            throw new ArgumentNullException(nameof(reqOption));
        }

        if (reqOption.FileLocation is null)
        {
            throw new ArgumentNullException(nameof(reqOption.FileLocation));
        }

        if (reqOption.Stream is null)
        {
            throw new ArgumentNullException(nameof(reqOption.Stream));
        }

        if (reqOption.UploadBufferSize == 0 || reqOption.UploadBufferSize > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(reqOption.UploadBufferSize),
                "UploadBufferSize must be a positive Int32.");
        }

        TusPatchResponse tusPatchResponse;
        if (reqOption.IsUploadDeferLength)
        {
            if (reqOption.UploadType == UploadType.Chunk)
            {
                tusPatchResponse = await TusPatchDeferLengthWithChunkAsync(httpClient, reqOption, ct);
            }
            else if (reqOption.UploadType == UploadType.Stream)
            {
                tusPatchResponse = await TusPatchDeferLengthWithStreamingAsync(httpClient, reqOption, ct);
            }
            else
            {
                throw new ArgumentOutOfRangeException(nameof(reqOption.UploadType));
            }
        }
        else
        {
            if (reqOption.UploadType == UploadType.Chunk)
            {
                tusPatchResponse = await TusPatchWithChunkAsync(httpClient, reqOption, ct);
            }
            else if (reqOption.UploadType == UploadType.Stream)
            {
                tusPatchResponse = await TusPatchWithStreamingAsync(httpClient, reqOption, ct);
            }
            else
            {
                throw new ArgumentOutOfRangeException(nameof(reqOption.UploadType));
            }
        }
        

        return tusPatchResponse;
    }
    
    // The input may have no length, so declare it when the end of the stream is reached.
     private static async Task<TusPatchResponse> TusPatchDeferLengthWithChunkAsync(HttpClient httpClient, TusPatchRequestOption reqOption, CancellationToken ct)
    {
        // Try to get total size, but handle streams where Length is not available
        long? totalSize = null;
        try
        {
            if (reqOption.Stream.CanSeek)
            {
                totalSize = reqOption.Stream.Length;
            }
        }
        catch
        {
            // Stream doesn't support length - use deferred length
        }
        
        long uploadedSize = 0;
        TusPatchResponse tusPatchResponse = new TusPatchResponse();
        HttpRequestMessage httpReqMsg = null;
        HttpResponseMessage response = null;
        try
        {
            var tusHeadRequestOption = new TusHeadRequestOption
            {
                FileLocation = reqOption.FileLocation,
                OnPreSendRequestAsync = reqOption.OnPreSendRequestAsync,
            };
            foreach (var header in reqOption.HttpHeaders)
            {
                tusHeadRequestOption.HttpHeaders.Add(header.Key, header.Value);
            }

            var tusHeadResp = await httpClient.TusHeadAsync(tusHeadRequestOption, ct);
            uploadedSize = tusHeadResp.UploadOffset;
            ValidateUploadSourceLength(tusHeadResp, totalSize);
            if (reqOption.Stream.CanSeek && uploadedSize != reqOption.Stream.Position)
            {
                reqOption.Stream.Seek(uploadedSize, SeekOrigin.Begin);
            }

            var buffer = new byte[reqOption.UploadBufferSize];
            bool declareLength = tusHeadResp.UploadLength < 0;
            bool reachedEndOfStream = false;
            while (!ct.IsCancellationRequested)
            {
                // For streams with known length, check if we're done
                if (totalSize.HasValue && totalSize.Value == uploadedSize)
                {
                    break;
                }

                var bytesReadCount = await reqOption.Stream.ReadAsync(buffer, 0, buffer.Length, ct);
                
                if (bytesReadCount == 0)
                {
                    if (totalSize.HasValue || uploadedSize < tusHeadResp.UploadLength)
                        throw new EndOfStreamException("The upload source ended before its declared length.");

                    reachedEndOfStream = true;
                    break;
                }
                
                httpReqMsg = new HttpRequestMessage(new HttpMethod("PATCH"), reqOption.FileLocation);
                httpReqMsg.Headers.Add(TusHeaders.TusResumable, reqOption.TusVersion.GetEnumDescription());
                if (declareLength && totalSize.HasValue)
                {
                    httpReqMsg.Headers.Add(TusHeaders.UploadLength, totalSize.Value.ToString());
                    declareLength = false;
                }

                httpReqMsg.Headers.Add(TusHeaders.UploadOffset, uploadedSize.ToString());
                reqOption.AddCustomHttpHeaders(httpReqMsg);
                httpReqMsg.Content = new ByteArrayContent(buffer, 0, bytesReadCount);
                httpReqMsg.Content.Headers.Add(TusHeaders.ContentType, TusHeaders.UploadContentTypeValue);

                if (reqOption.OnPreSendRequestAsync is not null)
                {
                    PreSendRequestEvent preSendRequestEvent = new PreSendRequestEvent(reqOption, httpReqMsg);
                    await reqOption.OnPreSendRequestAsync(preSendRequestEvent);
                }

                tusPatchResponse.OriginHttpRequestMessage = httpReqMsg;

                response = await httpClient.SendAsync(httpReqMsg, ct);

                if (response.StatusCode != HttpStatusCode.NoContent)
                {
                    throw new TusException($"patch response statusCode is {response.StatusCode.ToString()}",httpReqMsg,response);
                }

                var tusVersion = response.GetValueOfHeader(TusHeaders.TusResumable).ConvertToTusVersion();
                uploadedSize = ConfirmPatchOffset(httpReqMsg, response, checked(uploadedSize + bytesReadCount));

                tusPatchResponse.TusResumableVersion = tusVersion;

                if (reqOption.OnProgressAsync is not null)
                {
                    UploadProgressEvent uploadProgressEvent = new UploadProgressEvent(reqOption, totalSize)
                    {
                        UploadedSize = uploadedSize
                    };
                    await reqOption.OnProgressAsync(uploadProgressEvent);
                }
            }

            bool isDataComplete = totalSize.HasValue ? totalSize.Value == uploadedSize : reachedEndOfStream;
            if (isDataComplete && !ct.IsCancellationRequested)
            {
                if (declareLength)
                {
                    response = await SendFinalDeferredLengthPatchAsync(httpClient, reqOption, uploadedSize, ct);
                    httpReqMsg = response.RequestMessage;
                    tusPatchResponse.TusResumableVersion = response.GetValueOfHeader(TusHeaders.TusResumable).ConvertToTusVersion();
                }

                if (reqOption.OnCompletedAsync is not null)
                {
                    UploadCompletedEvent uploadCompletedEvent = new UploadCompletedEvent(reqOption, response);
                    await reqOption.OnCompletedAsync(uploadCompletedEvent);
                }
            }
        }
        catch (TusException tusException)
        {
            httpReqMsg = tusException.OriginHttpRequest;
            response = tusException.OriginHttpResponse;
            if(reqOption.OnFailedAsync is not null)
            {
                UploadExceptionEvent uploadExceptionEvent = new UploadExceptionEvent(reqOption, tusException)
                {
                    OriginHttpRequestMessage = httpReqMsg,
                    OriginResponseMessage = response
                };
                await reqOption.OnFailedAsync(uploadExceptionEvent);
            }
        }
        catch (Exception e)
        {
            if (reqOption.OnFailedAsync is not null)
            {
                UploadExceptionEvent uploadExceptionEvent = new UploadExceptionEvent(reqOption, e)
                {
                    OriginHttpRequestMessage = httpReqMsg,
                    OriginResponseMessage = response
                };
                await reqOption.OnFailedAsync(uploadExceptionEvent);
            }
        }
        tusPatchResponse.OriginHttpRequestMessage = httpReqMsg;
        tusPatchResponse.OriginResponseMessage = response;
        tusPatchResponse.UploadedSize = uploadedSize;

        return tusPatchResponse;
    }

    // The input may have no length, so declare it when the end of the stream is reached.
    private static async Task<TusPatchResponse> TusPatchDeferLengthWithStreamingAsync(HttpClient httpClient, TusPatchRequestOption reqOption, CancellationToken ct)
    {
        // Try to get total size, but handle streams where Length is not available
        long? totalSize = null;
        try
        {
            if (reqOption.Stream.CanSeek)
            {
                totalSize = reqOption.Stream.Length;
            }
        }
        catch
        {
            // Stream doesn't support length - use deferred length
        }
        
        long uploadedSize = 0;
        TusPatchResponse tusPatchResponse = new TusPatchResponse();
        HttpRequestMessage httpReqMsg = null;
        HttpResponseMessage response = null;
        try
        {
            var tusHeadRequestOption = new TusHeadRequestOption
            {
                FileLocation = reqOption.FileLocation,
                OnPreSendRequestAsync = reqOption.OnPreSendRequestAsync
            };
            foreach (var header in reqOption.HttpHeaders)
            {
                tusHeadRequestOption.HttpHeaders.Add(header.Key, header.Value);
            }

            var tusHeadResp = await httpClient.TusHeadAsync(tusHeadRequestOption, ct);
            uploadedSize = tusHeadResp.UploadOffset;
            ValidateUploadSourceLength(tusHeadResp, totalSize);

            if (reqOption.Stream.CanSeek && uploadedSize != reqOption.Stream.Position)
            {
                reqOption.Stream.Seek(uploadedSize, SeekOrigin.Begin);
            }

            UploadProgressEvent uploadProgressEvent = new UploadProgressEvent(reqOption, totalSize)
            {
                UploadedSize = uploadedSize
            };

            httpReqMsg = new HttpRequestMessage(new HttpMethod("PATCH"), reqOption.FileLocation);
            httpReqMsg.Headers.Add(TusHeaders.TusResumable, reqOption.TusVersion.GetEnumDescription());
            if (tusHeadResp.UploadLength < 0)
            {
                // Only set Upload-Length if we know the total size
                if (totalSize.HasValue)
                {
                    httpReqMsg.Headers.Add(TusHeaders.UploadLength, totalSize.Value.ToString());
                }
            }

            httpReqMsg.Headers.Add(TusHeaders.UploadOffset, uploadedSize.ToString());
            reqOption.AddCustomHttpHeaders(httpReqMsg);
            httpReqMsg.Content =
                new ProgressableStreamContentDeferLength(reqOption.Stream, reqOption.UploadBufferSize, OnUploadProgress);
            httpReqMsg.Content.Headers.Add(TusHeaders.ContentType, TusHeaders.UploadContentTypeValue);
            if (reqOption.OnPreSendRequestAsync is not null)
            {
                PreSendRequestEvent preSendRequestEvent = new PreSendRequestEvent(reqOption, httpReqMsg);
                await reqOption.OnPreSendRequestAsync(preSendRequestEvent);
            }

            tusPatchResponse.OriginHttpRequestMessage = httpReqMsg;

            response = await httpClient.SendAsync(httpReqMsg, ct);

            if (response.StatusCode != HttpStatusCode.NoContent)
            {
                throw new TusException($"patch response statusCode is {response.StatusCode.ToString()}",httpReqMsg,response);
            }

            var tusVersion = response.GetValueOfHeader(TusHeaders.TusResumable).ConvertToTusVersion();
            uploadedSize = ConfirmPatchOffset(httpReqMsg, response, uploadProgressEvent.UploadedSize);

            tusPatchResponse.TusResumableVersion = tusVersion;

            async Task OnUploadProgress(long offset)
            {
                uploadProgressEvent.UploadedSize = checked(tusHeadResp.UploadOffset + offset);
                if (reqOption.OnProgressAsync is not null)
                {
                    await reqOption.OnProgressAsync(uploadProgressEvent);
                }
            }

            if (uploadedSize < tusHeadResp.UploadLength)
                throw new EndOfStreamException("The upload source ended before its declared length.");

            // Only an upload whose length is still unknown needs a final PATCH.
            if (!totalSize.HasValue && tusHeadResp.UploadLength < 0)
            {
                response = await SendFinalDeferredLengthPatchAsync(httpClient, reqOption, uploadedSize, ct);
                var finalTusVersion = response.GetValueOfHeader(TusHeaders.TusResumable).ConvertToTusVersion();
                tusPatchResponse.TusResumableVersion = finalTusVersion;
            }
            
            // For streaming upload with known length, verify server received expected amount
            // For deferred-length, the server's 204 response confirms successful completion
            if (reqOption.OnCompletedAsync is not null)
            {
                bool isComplete = !totalSize.HasValue || (totalSize.Value == uploadedSize);
                
                if (isComplete)
                {
                    UploadCompletedEvent uploadCompletedEvent = new UploadCompletedEvent(reqOption, response);
                    await reqOption.OnCompletedAsync(uploadCompletedEvent);
                }
            }
        }
        catch (TusException tusException)
        {
            httpReqMsg = tusException.OriginHttpRequest;
            response = tusException.OriginHttpResponse;
            if (reqOption.OnFailedAsync is not null)
            {
                UploadExceptionEvent uploadExceptionEvent = new UploadExceptionEvent(reqOption, tusException)
                {
                    OriginHttpRequestMessage = httpReqMsg,
                    OriginResponseMessage = response
                };
                await reqOption.OnFailedAsync(uploadExceptionEvent);
            }
        }
        catch (Exception e)
        {
            if (reqOption.OnFailedAsync is not null)
            {
                UploadExceptionEvent uploadExceptionEvent = new UploadExceptionEvent(reqOption, e)
                {
                    OriginHttpRequestMessage = httpReqMsg,
                    OriginResponseMessage = response
                };
                await reqOption.OnFailedAsync(uploadExceptionEvent);
            }
        }

        tusPatchResponse.OriginHttpRequestMessage = httpReqMsg;
        tusPatchResponse.OriginResponseMessage = response;
        tusPatchResponse.UploadedSize = uploadedSize;
        return tusPatchResponse;
    }

    // Declare the final length with an empty PATCH once the stream has ended.
    private static async Task<HttpResponseMessage> SendFinalDeferredLengthPatchAsync(
        HttpClient httpClient,
        TusPatchRequestOption reqOption,
        long uploadedSize,
        CancellationToken ct)
    {
        var httpReqMsg = new HttpRequestMessage(new HttpMethod("PATCH"), reqOption.FileLocation);
        httpReqMsg.Headers.Add(TusHeaders.TusResumable, reqOption.TusVersion.GetEnumDescription());
        httpReqMsg.Headers.Add(TusHeaders.UploadLength, uploadedSize.ToString());
        httpReqMsg.Headers.Add(TusHeaders.UploadOffset, uploadedSize.ToString());
        reqOption.AddCustomHttpHeaders(httpReqMsg);
        httpReqMsg.Content = new ByteArrayContent(Array.Empty<byte>());
        httpReqMsg.Content.Headers.Add(TusHeaders.ContentType, TusHeaders.UploadContentTypeValue);

        if (reqOption.OnPreSendRequestAsync is not null)
        {
            PreSendRequestEvent preSendRequestEvent = new PreSendRequestEvent(reqOption, httpReqMsg);
            await reqOption.OnPreSendRequestAsync(preSendRequestEvent);
        }

        var response = await httpClient.SendAsync(httpReqMsg, ct);
        
        if (response.StatusCode != HttpStatusCode.NoContent)
        {
            throw new TusException($"patch response statusCode is {response.StatusCode.ToString()}",httpReqMsg,response);
        }

        // The final PATCH declares the length without advancing the offset.
        ConfirmPatchOffset(httpReqMsg, response, uploadedSize);
        return response;
    }


    private static async Task<TusPatchResponse> TusPatchWithStreamingAsync(HttpClient httpClient, TusPatchRequestOption reqOption,
        CancellationToken ct)
    {
        long totalSize = reqOption.Stream.Length;
        long uploadedSize = 0;
        TusPatchResponse tusPatchResponse = new TusPatchResponse();
        HttpRequestMessage httpReqMsg = null;
        HttpResponseMessage response = null;
        try
        {
            var tusHeadRequestOption = new TusHeadRequestOption
            {
                FileLocation = reqOption.FileLocation,
                OnPreSendRequestAsync = reqOption.OnPreSendRequestAsync
            };
            foreach (var header in reqOption.HttpHeaders)
            {
                tusHeadRequestOption.HttpHeaders.Add(header.Key, header.Value);
            }

            var tusHeadResp = await httpClient.TusHeadAsync(tusHeadRequestOption, ct);
            uploadedSize = tusHeadResp.UploadOffset;
            ValidateUploadSourceLength(tusHeadResp, totalSize);

            if (uploadedSize != reqOption.Stream.Position)
            {
                reqOption.Stream.Seek(uploadedSize, SeekOrigin.Begin);
            }

            UploadProgressEvent uploadProgressEvent = new UploadProgressEvent(reqOption, totalSize)
            {
                UploadedSize = uploadedSize
            };

            httpReqMsg = new HttpRequestMessage(new HttpMethod("PATCH"), reqOption.FileLocation);
            httpReqMsg.Headers.Add(TusHeaders.TusResumable, reqOption.TusVersion.GetEnumDescription());
            if (tusHeadResp.UploadLength < 0)
            {
                httpReqMsg.Headers.Add(TusHeaders.UploadLength, totalSize.ToString());
            }

            httpReqMsg.Headers.Add(TusHeaders.UploadOffset, reqOption.Stream.Position.ToString());
            reqOption.AddCustomHttpHeaders(httpReqMsg);
            httpReqMsg.Content =
                new ProgressableStreamContent(reqOption.Stream, reqOption.UploadBufferSize, OnUploadProgress);
            httpReqMsg.Content.Headers.Add(TusHeaders.ContentType, TusHeaders.UploadContentTypeValue);
            if (reqOption.OnPreSendRequestAsync is not null)
            {
                PreSendRequestEvent preSendRequestEvent = new PreSendRequestEvent(reqOption, httpReqMsg);
                await reqOption.OnPreSendRequestAsync(preSendRequestEvent);
            }

            tusPatchResponse.OriginHttpRequestMessage = httpReqMsg;

            response = await httpClient.SendAsync(httpReqMsg, ct);

            if (response.StatusCode != HttpStatusCode.NoContent)
            {
                throw new TusException($"patch response statusCode is {response.StatusCode.ToString()}",httpReqMsg,response);
            }

            var tusVersion = response.GetValueOfHeader(TusHeaders.TusResumable).ConvertToTusVersion();
            uploadedSize = ConfirmPatchOffset(httpReqMsg, response, totalSize);

            tusPatchResponse.TusResumableVersion = tusVersion;

            async Task OnUploadProgress(long offset)
            {
                uploadedSize = offset;
                uploadProgressEvent.UploadedSize = uploadedSize;
                if (reqOption.OnProgressAsync is not null)
                {
                    await reqOption.OnProgressAsync(uploadProgressEvent);
                }
            }

            if (totalSize == uploadedSize)
            {
                if (reqOption.OnCompletedAsync is not null)
                {
                    UploadCompletedEvent uploadCompletedEvent = new UploadCompletedEvent(reqOption, response);
                    await reqOption.OnCompletedAsync(uploadCompletedEvent);
                }
            }
        }
        catch (TusException tusException)
        {
            httpReqMsg = tusException.OriginHttpRequest;
            response = tusException.OriginHttpResponse;
            if (reqOption.OnFailedAsync is not null)
            {
                UploadExceptionEvent uploadExceptionEvent = new UploadExceptionEvent(reqOption, tusException)
                {
                    OriginHttpRequestMessage = httpReqMsg,
                    OriginResponseMessage = response
                };
                await reqOption.OnFailedAsync(uploadExceptionEvent);
            }
        }
        catch (Exception e)
        {
            if (reqOption.OnFailedAsync is not null)
            {
                UploadExceptionEvent uploadExceptionEvent = new UploadExceptionEvent(reqOption, e)
                {
                    OriginHttpRequestMessage = httpReqMsg,
                    OriginResponseMessage = response
                };
                await reqOption.OnFailedAsync(uploadExceptionEvent);
            }
        }

        tusPatchResponse.OriginHttpRequestMessage = httpReqMsg;
        tusPatchResponse.OriginResponseMessage = response;
        tusPatchResponse.UploadedSize = uploadedSize;
        return tusPatchResponse;
    }

    /// <summary>Queries the server for the tus versions and extensions it supports.</summary>
    /// <param name="httpClient">The HTTP client used to send the request.</param>
    /// <param name="reqOption">The tus server endpoint and any additional headers.</param>
    /// <param name="ct">A token that requests cancellation of the operation.</param>
    /// <returns>The supported protocol versions and extension names.</returns>
    /// <exception cref="ArgumentNullException">The options or server endpoint are missing.</exception>
    /// <exception cref="Infrastructure.TusException">The server rejected OPTIONS or omitted a required protocol header.</exception>
    /// <exception cref="OperationCanceledException">The request was canceled.</exception>
    public static async Task<TusOptionResponse> TusOptionAsync(this HttpClient httpClient,TusOptionRequestOption reqOption, CancellationToken ct)
    {
        if (reqOption is null)
        {
            throw new ArgumentNullException(nameof(reqOption));
        }

        if (reqOption.Endpoint is null)
        {
            throw new ArgumentNullException(nameof(reqOption.Endpoint));
        }
        var httpReqMsg = new HttpRequestMessage(HttpMethod.Options, reqOption.Endpoint);
        reqOption.AddCustomHttpHeaders(httpReqMsg);
        
        if (reqOption.OnPreSendRequestAsync is not null)
        {
            PreSendRequestEvent preSendRequestEvent = new PreSendRequestEvent(reqOption, httpReqMsg);
            await reqOption.OnPreSendRequestAsync(preSendRequestEvent);
        }
        var response = await httpClient.SendAsync(httpReqMsg, ct);
        if (response.StatusCode != HttpStatusCode.OK && 
            response.StatusCode != HttpStatusCode.NoContent)
        {
            throw new TusException($"options response statusCode is {response.StatusCode}",httpReqMsg,response);
        }
        TusOptionResponse tusOptionResponse = new TusOptionResponse();
        tusOptionResponse.OriginHttpRequestMessage = httpReqMsg;
        tusOptionResponse.OriginResponseMessage = response;
        
        var tusVersion = response.GetValueOfHeader(TusHeaders.TusResumable).ConvertToTusVersion();
        tusOptionResponse.TusResumableVersion = tusVersion;
        
        var tusVersionStr = response.GetValueOfHeader(TusHeaders.TusVersion);
        if (!string.IsNullOrWhiteSpace(tusVersionStr))
        {
            tusOptionResponse.TusVersions = tusVersionStr.Split(',').ToList();
        }

        var tusExtensionStr = response.GetValueOfHeader(TusHeaders.TusExtension);
        if (!string.IsNullOrWhiteSpace(tusExtensionStr))
        {
            tusOptionResponse.TusExtensions = tusExtensionStr.Split(',').ToList();
        }

        return tusOptionResponse;
    }


    /// <summary>Deletes a tus upload on a server that supports the termination extension.</summary>
    /// <param name="httpClient">The HTTP client used to send the request.</param>
    /// <param name="reqOption">The upload URL to delete and any additional headers.</param>
    /// <param name="ct">A token that requests cancellation of the operation.</param>
    /// <returns>The server response to the DELETE request.</returns>
    /// <exception cref="ArgumentNullException">The options or upload URL are missing.</exception>
    /// <exception cref="Infrastructure.TusException">The server rejected deletion or omitted a required protocol header.</exception>
    /// <exception cref="OperationCanceledException">The request was canceled.</exception>
    public static async Task<TusDeleteResponse> TusDeleteAsync(this HttpClient httpClient, TusDeleteRequestOption reqOption, CancellationToken ct)
    {
        if (reqOption is null)
        {
            throw new ArgumentNullException(nameof(reqOption));
        }

        if (reqOption.FileLocation is null)
        {
            throw new ArgumentNullException(nameof(reqOption.FileLocation));
        }
        
        var httpReqMsg = new HttpRequestMessage(HttpMethod.Delete, reqOption.FileLocation);
        httpReqMsg.Headers.Add(TusHeaders.TusResumable,reqOption.TusVersion.GetEnumDescription());
        reqOption.AddCustomHttpHeaders(httpReqMsg);
        
        if (reqOption.OnPreSendRequestAsync is not null)
        {
            PreSendRequestEvent preSendRequestEvent = new PreSendRequestEvent(reqOption, httpReqMsg);
            await reqOption.OnPreSendRequestAsync(preSendRequestEvent);
        }
        var response = await httpClient.SendAsync(httpReqMsg, ct);
        if (response.StatusCode != HttpStatusCode.NoContent)
        {
            throw new TusException($"delete response statusCode is {response.StatusCode}",httpReqMsg,response);
        }
        
        var tusVersion = response.GetValueOfHeader(TusHeaders.TusResumable).ConvertToTusVersion();
        

        var tusResp = new TusDeleteResponse
        {
            OriginHttpRequestMessage = httpReqMsg,
            OriginResponseMessage = response,
            TusResumableVersion = tusVersion
        };

        return tusResp;
    }

    /// <summary>Downloads a file using HTTP GET, optionally resuming a verified partial download.</summary>
    /// <remarks>
    /// Resuming requires the original file prefix, a matching strong ETag and a single HTTP 206 response
    /// covering the remaining range. Transfer errors propagate after the failure callback.
    /// </remarks>
    /// <param name="httpClient">The HTTP client used to send the request.</param>
    /// <param name="reqOption">The download URL, caller-owned output stream and optional checkpoint for that stream.</param>
    /// <param name="ct">A token that requests cancellation of the operation.</param>
    /// <returns>The final byte counts and HTTP messages. Dispose the response and close the output stream separately.</returns>
    /// <exception cref="ArgumentNullException">A required client, option, URI or output stream is missing.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The download buffer size must fit a positive Int32.</exception>
    /// <exception cref="ArgumentException">The stream, URL, request headers or checkpoint are incompatible.</exception>
    /// <exception cref="Infrastructure.TusException">The response status, byte range or strong ETag failed validation.</exception>
    /// <exception cref="System.IO.IOException">The stream failed or the transfer ended before the expected length.</exception>
    /// <exception cref="OperationCanceledException">The download was canceled.</exception>
    public static Task<TusDownloadResponse> TusDownloadAsync(this HttpClient httpClient,
        TusDownloadRequestOption reqOption, CancellationToken ct = default)
        => DownloadTransfer.RunAsync(httpClient, reqOption, ct);
}
