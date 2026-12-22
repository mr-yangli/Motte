using Motte.Data;
using Motte.Modularity;

namespace Motte.Domain;

/// <summary>Composition marker for the domain building blocks.</summary>
[DependsOn(typeof(MotteDddDomainSharedModule), typeof(MotteDataModule))]
public sealed class MotteDddDomainModule : MotteModule;
