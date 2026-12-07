namespace BookCatalog.Gateway.Services;

public sealed class UnavailableContainerControl : IContainerControl
{
    public Task<IReadOnlyList<ContainerInfo>> ListAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ContainerInfo>>([]);

    public Task<ContainerInfo> SetStateAsync(string service, string desiredState, CancellationToken cancellationToken) =>
        throw new ContainerControlUnavailableException("Container controls are disabled in this deployment.");
}
