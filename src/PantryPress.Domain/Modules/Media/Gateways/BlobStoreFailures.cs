using Azure;

namespace PantryPress.Domain.Modules.Media.Gateways;

/// <summary>
/// What counts as the blob store's own failure when the SDK gives up after its retries (PP6.2, PP6.3). Azure.Core throws an
/// <see cref="AggregateException"/> when every try failed with an exception rather than an answer - a refused connection, a
/// name that does not resolve, a network timeout - and its download stream does the same partway through a read. Those are
/// the store being away, and leave Media's gateways as <see cref="MediaStorageUnavailableException"/>; an aggregate holding
/// anything else is a bug, and leaves as it is.
/// </summary>
internal static class BlobStoreFailures
{
    public static bool AreAll(AggregateException failure) =>
        failure.Flatten().InnerExceptions is { Count: > 0 } inner
        && inner.All(e => e is RequestFailedException or IOException or TimeoutException or OperationCanceledException
            or System.Net.Http.HttpRequestException);
}
