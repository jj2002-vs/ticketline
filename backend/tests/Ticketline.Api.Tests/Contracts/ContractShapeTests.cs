using System.Text.Json.Nodes;

namespace Ticketline.Api.Tests.Contracts;

public sealed class ContractShapeTests
{
    private const string Sample = """
        {
          "id": 1,
          "kind": "Breached",
          "acknowledgedAt": null,
          "ticket": { "id": 1001, "reference": "TL-1001", "priority": "High" },
          "tags": [{ "name": "vpn" }, { "name": "laptop" }],
          "errors": { "title": ["Enter a title."] }
        }
        """;

    private static List<string> Compare(string live) => ContractShape.Compare(JsonNode.Parse(Sample), JsonNode.Parse(live));

    [Fact]
    public void The_same_structure_with_other_values_matches()
    {
        Assert.Empty(Compare("""
            {
              "id": 7, "kind": "AtRisk", "acknowledgedAt": "2027-01-14T09:30:00+00:00",
              "ticket": { "id": 1002, "reference": "TL-1002", "priority": "Low" },
              "tags": [], "errors": { "categoryId": ["Choose a category."], "urgency": ["Choose one."] }
            }
            """));
    }

    [Fact]
    public void Null_matches_any_kind_either_way()
    {
        Assert.Empty(Compare("""
            { "id": 1, "kind": null, "acknowledgedAt": null, "ticket": null, "tags": null, "errors": null }
            """));
    }

    [Fact]
    public void A_renamed_nested_field_is_reported_as_missing_and_unexpected()
    {
        var problems = Compare("""
            {
              "id": 1, "kind": "Breached", "acknowledgedAt": null,
              "ticket": { "id": 1001, "ticketReference": "TL-1001", "priority": "High" },
              "tags": [{ "name": "vpn" }], "errors": {}
            }
            """);

        Assert.Equal(
        [
            "$.ticket.ticketReference: the API returned it but it isn't in the contract",
            "$.ticket.reference: in the contract but missing from the API's response",
        ], problems);
    }

    [Fact]
    public void A_flattened_object_and_a_changed_kind_are_reported()
    {
        var problems = Compare("""
            { "id": "1", "kind": "Breached", "acknowledgedAt": null, "ticket": 1001, "tags": [{ "name": 3 }], "errors": {} }
            """);

        Assert.Equal(
        [
            "$.id: the contract has number, the API returned string",
            "$.ticket: the contract has object, the API returned number",
            "$.tags[].name: the contract has string, the API returned number",
        ], problems);
    }
}
