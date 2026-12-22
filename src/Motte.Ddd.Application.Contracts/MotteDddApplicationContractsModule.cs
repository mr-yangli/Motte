using Motte.Data;
using Motte.Modularity;

namespace Motte.Application;

/// <summary>Composition marker for shared application-layer DTO and service contracts.</summary>
[DependsOn(typeof(MotteDataModule))]
public sealed class MotteDddApplicationContractsModule : MotteModule;
