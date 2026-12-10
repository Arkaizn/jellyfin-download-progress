namespace Jellyfin.Plugin.DownloadProgress.Clients;

/// <summary>
/// A failed call to an external service. The message never contains a URL, header or body,
/// because those can carry credentials (SABnzbd takes its key in the query string).
/// </summary>
public sealed class ServiceException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ServiceException"/> class.
    /// </summary>
    /// <param name="service">The service.</param>
    /// <param name="reason">What went wrong, in plain words, without URLs.</param>
    /// <param name="statusCode">The HTTP status, if any.</param>
    public ServiceException(ServiceKind service, string reason, int? statusCode = null)
        : base($"{service}: {reason}")
    {
        Service = service;
        Reason = reason;
        StatusCode = statusCode;
    }

    /// <summary>Initializes a new instance of the <see cref="ServiceException"/> class.</summary>
    public ServiceException()
    {
        Reason = string.Empty;
    }

    /// <summary>Initializes a new instance of the <see cref="ServiceException"/> class.</summary>
    /// <param name="message">The message.</param>
    public ServiceException(string message)
        : base(message)
    {
        Reason = message;
    }

    /// <summary>Initializes a new instance of the <see cref="ServiceException"/> class.</summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">Not kept: inner exceptions can carry URLs.</param>
    public ServiceException(string message, Exception innerException)
        : base(message)
    {
        _ = innerException;
        Reason = message;
    }

    /// <summary>Gets the service.</summary>
    public ServiceKind Service { get; }

    /// <summary>Gets the plain reason.</summary>
    public string Reason { get; }

    /// <summary>Gets the HTTP status code, if the service answered.</summary>
    public int? StatusCode { get; }

    /// <summary>Gets a value indicating whether the service could not be reached at all.</summary>
    public bool Unreachable => StatusCode is null;
}
