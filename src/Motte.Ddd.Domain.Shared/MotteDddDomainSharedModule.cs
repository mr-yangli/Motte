using Motte.Data;
using Motte.Modularity;
using Motte.MultiTenancy;

namespace Motte.Domain;

/// <summary>Composition marker for shared domain contracts such as distributed entity event payloads.</summary>
[DependsOn(typeof(MotteDataModule), typeof(MotteMultiTenancyAbstractionsModule))]
public sealed class MotteDddDomainSharedModule : MotteModule;
