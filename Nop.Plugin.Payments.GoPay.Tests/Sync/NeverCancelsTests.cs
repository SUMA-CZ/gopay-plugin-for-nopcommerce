using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using AwesomeAssertions;
using Nop.Core.Domain.Orders;
using Nop.Services.Orders;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Sync;

/// <summary>
/// The plugin never cancels an order: its assembly, compiled views included, has no reference to nopCommerce's
/// operation that cancels an order, and none to the setters of the order status.
/// A call to a method of another assembly cannot be compiled without such a reference
/// </summary>
[TestFixture]
public class NeverCancelsTests
{
    /// <summary>
    /// Get the members of other assemblies that the plugin assembly refers to, as "Type.Member"
    /// </summary>
    private static HashSet<string> GetReferencedMembers()
    {
        using var stream = File.OpenRead(typeof(GoPayDefaults).Assembly.Location);
        using var reader = new PEReader(stream);
        var metadata = reader.GetMetadataReader();

        var members = new HashSet<string>(StringComparer.Ordinal);
        foreach (var handle in metadata.MemberReferences)
        {
            var member = metadata.GetMemberReference(handle);
            var typeName = member.Parent.Kind == HandleKind.TypeReference
                ? metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)member.Parent).Name)
                : member.Parent.Kind.ToString();
            members.Add($"{typeName}.{metadata.GetString(member.Name)}");
        }

        return members;
    }

    [Test]
    public void SearchSeesTheCallsThePluginMakes()
    {
        var members = GetReferencedMembers();

        members.Should().Contain($"{nameof(IOrderProcessingService)}.{nameof(IOrderProcessingService.MarkOrderAsPaidAsync)}");
        members.Should().Contain($"{nameof(IOrderProcessingService)}.{nameof(IOrderProcessingService.CanMarkOrderAsPaid)}");
        members.Should().Contain($"{nameof(Order)}.set_{nameof(Order.CaptureTransactionId)}");
    }

    [Test]
    public void NoCodeOfThePluginCancelsAnOrder()
    {
        var members = GetReferencedMembers();

        members.Where(member => member.EndsWith($".{nameof(IOrderProcessingService.CancelOrderAsync)}", StringComparison.Ordinal))
            .Should().BeEmpty("the plugin never cancels an order");
        members.Should().NotContain($"{nameof(Order)}.set_{nameof(Order.OrderStatus)}");
        members.Should().NotContain($"{nameof(Order)}.set_{nameof(Order.OrderStatusId)}");
    }
}
