using Motte.Authorization;
using Motte.Domain;
using Motte.Modularity;
using Motte.ObjectMapping;
using Motte.Security;
using Motte.Uow;
using Motte.Validation;

namespace Motte.Application;

/// <summary>Composition marker for application service base classes and application-layer helpers.</summary>
[DependsOn(
    typeof(MotteDddDomainModule),
    typeof(MotteDddApplicationContractsModule),
    typeof(MotteSecurityModule),
    typeof(MotteObjectMappingModule),
    typeof(MotteValidationModule),
    typeof(MotteAuthorizationAbstractionsModule),
    typeof(MotteUowModule))]
public sealed class MotteDddApplicationModule : MotteModule;
