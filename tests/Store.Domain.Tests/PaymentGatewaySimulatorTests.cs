namespace Store.Domain.Tests;

using Store.Domain.Clients;

public class PaymentGatewaySimulatorTests
{
    [Fact]
    public void ProcessPaymentResponse_WhenApproved_ShouldContainTransactionId()
    {
        // Arrange & Act
        var response = new ProcessPaymentResponse(
            Approved: true,
            TransactionId: "tx_sim_1234567890",
            FailureReason: null
        );

        // Assert
        Assert.True(response.Approved);
        Assert.StartsWith("tx_sim_", response.TransactionId);
        Assert.Null(response.FailureReason);
    }

    [Fact]
    public void ProcessPaymentResponse_WhenRejected_ShouldContainReasonAndNoTransaction()
    {
        // Arrange & Act
        var response = new ProcessPaymentResponse(
            Approved: false,
            TransactionId: string.Empty,
            FailureReason: "Transação não autorizada pela emissora do cartão."
        );

        // Assert
        Assert.False(response.Approved);
        Assert.Empty(response.TransactionId);
        Assert.NotNull(response.FailureReason);
    }

    [Theory]
    [InlineData("Saul Recusar", "saulmarinho@example.com.br", true)]
    [InlineData("Saul", "saul@fail.com", true)]
    [InlineData("Saul", "saul@recusado.com.br", true)]
    [InlineData("Saul Rejeitar", "saulmarinho@example.com.br", true)]
    [InlineData("Saul Rejeitado", "saulmarinho@example.com.br", true)]
    [InlineData("Saul Santos", "saulmarinho@example.com.br", false)]
    public void CustomerNameOrEmail_IdentifiesRejectionTriggerProperly(string name, string email, bool expectedRejection)
    {
        // Act
        var shouldReject = name.Contains("recusa", StringComparison.OrdinalIgnoreCase)
                        || name.Contains("rejeit", StringComparison.OrdinalIgnoreCase)
                        || email.Contains("recusa", StringComparison.OrdinalIgnoreCase)
                        || email.Contains("rejeit", StringComparison.OrdinalIgnoreCase)
                        || email.Contains("fail", StringComparison.OrdinalIgnoreCase);

        // Assert
        Assert.Equal(expectedRejection, shouldReject);
    }
}
