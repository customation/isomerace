using Riok.Mapperly.Abstractions;

namespace Customation.IsomerAce.Benchmarks;

/// <summary>
/// The benchmark pairs for Mapperly, which generates its mapping code at
/// compile time from these declarations.
/// </summary>
[Mapper]
public static partial class MapperlyMaps
{
    public static partial PersonDto ToDto(Person person);

    public static partial InvoiceDto ToDto(Invoice invoice);

    [MapProperty(nameof(InvoiceDto.CustomerFirstName), "Customer.FirstName")]
    [MapProperty(nameof(InvoiceDto.CustomerEmail), "Customer.Email")]
    public static partial Invoice FromDto(InvoiceDto invoice);

    [MapDerivedType<Circle, CircleDto>]
    [MapDerivedType<Square, SquareDto>]
    public static partial ShapeDto ToDto(Shape shape);

    public static partial List<ShapeDto> ToDtos(List<Shape> shapes);
}

/// <summary>The pair with a cycle, which needs Mapperly's reference handling.</summary>
[Mapper(UseReferenceHandling = true)]
public static partial class MapperlyCycleMaps
{
    public static partial TeamDto ToDto(Team team);
}
