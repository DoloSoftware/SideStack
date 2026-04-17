using System.Text.Json;
using SideStack.Contracts;

namespace SideStack.Tests;

public sealed class ApiDocumentLoaderTests
{
    private static readonly string FixturesDirectory =
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Fixtures"));

    [Fact]
    public void Loads_swagger12_resource_listing_documents()
    {
        using var document = LoadJson("serviceStack/swagger12/order-detail/resource-listing.json");
        var normalized = ApiDocumentLoader.Load("order-detail-resource-listing", document);

        Assert.Equal(ApiDocumentFormat.ServiceStackSwagger12ResourceListing, normalized.Format);
        Assert.Single(normalized.ResourceDocuments);
        Assert.Equal("/orders", normalized.ResourceDocuments[0].Path);
        Assert.Empty(normalized.Operations);
    }

    [Fact]
    public void Loads_swagger12_api_declarations_and_merges_route_aliases()
    {
        using var document = LoadJson("serviceStack/swagger12/order-detail/orders.api.json");
        var normalized = ApiDocumentLoader.Load("order-detail-api", document);

        Assert.Equal(ApiDocumentFormat.ServiceStackSwagger12ApiDeclaration, normalized.Format);
        var operation = Assert.Single(normalized.Operations);
        Assert.Equal("GetOrderDetail", operation.OperationId);
        Assert.Equal("GET", operation.Method);
        Assert.Equal(2, operation.Routes.Count);
        Assert.Contains("/orders/{Id}", operation.Routes);
        Assert.Contains("/legacy-orders/{Id}", operation.Routes);
        Assert.Equal("OrderResponse", operation.ResponseType?.SchemaId);
        Assert.Contains(operation.Parameters, parameter => parameter.Location == ApiParameterLocation.Path && parameter.Type.Name == "integer" && parameter.Type.Format == "int32");
        Assert.Contains(operation.Parameters, parameter => parameter.Location == ApiParameterLocation.Query && parameter.EnumValues.SequenceEqual(["none", "summary", "full"]));
        Assert.Equal("CUSTOMERNAME", normalized.Schemas["OrderDto"].Properties["customer_name"].ComparableName);
        Assert.True(normalized.Schemas["OrderDto"].DeclaredPropertiesOnly);
    }

    [Fact]
    public void Loads_swagger12_body_form_and_header_parameter_metadata()
    {
        using var document = LoadJson("serviceStack/swagger12/attachment-command/attachments.api.json");
        var normalized = ApiDocumentLoader.Load("attachment-command-api", document);

        var operation = Assert.Single(normalized.Operations);
        Assert.Equal("POST", operation.Method);
        Assert.Equal("AttachmentCommand", operation.RequestBodyType?.SchemaId);
        Assert.Contains(operation.Parameters, parameter => parameter.Location == ApiParameterLocation.Header && parameter.Name == "X-Tenant" && parameter.Required);
        Assert.Contains(operation.Parameters, parameter => parameter.Location == ApiParameterLocation.Form && parameter.Name == "upload_mode");
        Assert.Contains(operation.Parameters, parameter => parameter.Location == ApiParameterLocation.Body && parameter.Type.SchemaId == "AttachmentCommand");
        Assert.True(normalized.Schemas["AttachmentCommand"].DeclaredPropertiesOnly);
    }

    [Fact]
    public void Loads_openapi20_documents_and_preserves_verb_expansion()
    {
        using var document = LoadJson("serviceStack/openapi20/customer-search/openapi.json");
        var normalized = ApiDocumentLoader.Load("customer-search-openapi20", document);

        Assert.Equal(ApiDocumentFormat.ServiceStackOpenApi20, normalized.Format);
        Assert.Equal(2, normalized.Operations.Count);
        Assert.Contains(normalized.Operations, operation => operation.OperationId == "SearchCustomers_Get" && operation.Method == "GET");
        Assert.Contains(normalized.Operations, operation => operation.OperationId == "SearchCustomers_Post" && operation.Method == "POST");
        Assert.Equal("CustomerSearchResponse", normalized.Operations.Single(operation => operation.OperationId == "SearchCustomers_Get").ResponseType?.SchemaId);
        Assert.Equal("SearchCustomers", normalized.Operations.Single(operation => operation.OperationId == "SearchCustomers_Post").RequestBodyType?.SchemaId);
        Assert.Equal("DISPLAYNAME", normalized.Schemas["CustomerSummary"].Properties["displayName"].ComparableName);
    }

    [Fact]
    public void Loads_target_openapi30_documents()
    {
        using var document = LoadJson("targets/order-detail.openapi3.json");
        var normalized = ApiDocumentLoader.Load("order-detail-target", document);

        Assert.Equal(ApiDocumentFormat.TargetOpenApi30, normalized.Format);
        var operation = Assert.Single(normalized.Operations);
        Assert.Equal("Orders_GetDetail", operation.OperationId);
        Assert.Equal("GET", operation.Method);
        Assert.Equal("/orders/{id}", Assert.Single(operation.Routes));
        Assert.Equal("OrderResultEnvelope", operation.ResponseType?.SchemaId);
        Assert.Equal("CUSTOMERNAME", normalized.Schemas["OrderModel"].Properties["customerName"].ComparableName);
    }

    private static JsonDocument LoadJson(string relativePath)
    {
        var normalizedRelativePath = relativePath.Replace('/', Path.DirectorySeparatorChar);
        var fullPath = Path.Combine(FixturesDirectory, normalizedRelativePath);
        return JsonDocument.Parse(File.ReadAllText(fullPath));
    }
}
