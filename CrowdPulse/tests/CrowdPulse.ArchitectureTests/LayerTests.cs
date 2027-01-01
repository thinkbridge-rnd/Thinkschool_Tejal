using System.Reflection;
using CrowdPulse.Modules.Bookings.Application;
using CrowdPulse.Modules.Bookings.Domain;
using CrowdPulse.Modules.CheckIn.Domain;
using CrowdPulse.Modules.Events.Domain;
using CrowdPulse.Modules.Payments.Application;
using CrowdPulse.Modules.Ticketing.Application;
using CrowdPulse.Modules.Ticketing.Domain;
using NetArchTest.Rules;

namespace CrowdPulse.ArchitectureTests;

public class LayerTests
{
    private static readonly string[] Frameworks = ["Microsoft.EntityFrameworkCore", "Microsoft.AspNetCore"];

    public static TheoryData<Type> CoreLayers =>
    [
        typeof(Booking), typeof(PlaceBookingHandler), typeof(TicketType), typeof(TicketReservations)
    ];

    public static TheoryData<Type> SingleProjectModules =>
    [
        typeof(Event), typeof(IPaymentProvider), typeof(AdmissionTicket)
    ];

    [Theory]
    [MemberData(nameof(CoreLayers))]
    public void DomainAndApplication_DoNotUseFrameworks(Type marker) =>
        AssertIndependent(Types.InAssembly(marker.Assembly).That().ResideInNamespace("CrowdPulse"), Frameworks);

    // These modules keep their layers in folders, so the compiler cannot enforce the direction.
    [Theory]
    [MemberData(nameof(SingleProjectModules))]
    public void FolderLayers_PointInwards(Type marker)
    {
        var module = marker.Assembly.GetName().Name;

        AssertIndependent(InLayer(marker.Assembly, $"{module}.Domain"),
            [$"{module}.Application", $"{module}.Infrastructure", .. Frameworks]);
        AssertIndependent(InLayer(marker.Assembly, $"{module}.Application"),
            [$"{module}.Infrastructure", .. Frameworks]);
    }

    private static PredicateList InLayer(Assembly assembly, string layer) =>
        Types.InAssembly(assembly).That().ResideInNamespace(layer);

    private static void AssertIndependent(PredicateList types, string[] forbidden)
    {
        var result = types.ShouldNot().HaveDependencyOnAny(forbidden).GetResult();

        Assert.True(result.IsSuccessful, string.Join(", ", result.FailingTypeNames ?? []));
    }
}
