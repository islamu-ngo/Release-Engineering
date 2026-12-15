namespace Release.Application.Ports;

public interface IReleaseRenderer
{
    Task<OperationResult<RenderedPublication>> RenderAsync(
        PreparationRequest request, PublicationProjection projection, CancellationToken cancellationToken);
}
