using CastorApplication.Services;
using CastorApplication.Services.Studio;
using CastorApplication.ViewModels.CustomSources;

namespace CastorApplication.ViewModels.Scenes;

internal interface IAddSourceDialogViewModelFactory
{
    AddSourceDialogViewModel Create(SceneItemViewModel? scene);
}

internal sealed class AddSourceDialogViewModelFactory(
    ISourceRuntime runtime,
    StatusMessageService messages,
    IRtmpDiscoveryService discovery,
    CustomSourceCatalog customSources) : IAddSourceDialogViewModelFactory
{
    public AddSourceDialogViewModel Create(SceneItemViewModel? scene) => new(runtime, scene, messages, discovery, customSources);
}
