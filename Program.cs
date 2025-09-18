public class PayoutInstruction {
    public Guid RecipientId { get; set; }
    public decimal Amount { get; set; }
}

public class PaymentIntentConfirmedEvent {
    public Guid PaymentIntentId { get; set; }
    public decimal TotalAmount { get; set; }
    public List<PayoutInstruction> Payouts { get; set; }
    // ... outros detalhes ...
}

public class PaymentConfirmedHandler
{
    // ... construtor injetando IAcquirerGateway, ILedgerService, IFraudClient, IDistributedCache ...

    public async Task HandleAsync(PaymentIntentConfirmedEvent message)
    {
        var paymentIntentId = message.PaymentIntentId;

        // 1. Verificação de idempotência (com a falha já discutida anteriormente).
        var cacheKey = $"processed_event_{paymentIntentId}";
        if (await _cache.GetStringAsync(cacheKey) != null) { return; }

        // 2. Verificação de fraude.
        var fraudResult = await _fraudClient.AnalyzeAsync(message.PaymentDetails);
        if (fraudResult.Score > 0.8) {
            Console.WriteLine($"Payment {paymentIntentId} flagged as fraud. Aborting.");
            // TODO: Falha no tratamento de rejeição (já discutida).
            return; 
        }

        // 3. Processar o pagamento principal com o provedor.
        var processingResult = await _acquirerGateway.ProcessPaymentAsync(message.PaymentDetails);
        if (!processingResult.IsSuccess) {
            throw new InvalidOperationException($"Acquirer failed for {paymentIntentId}");
        }

        // 4. [NOVA LÓGICA] Registrar cada payout individualmente no ledger.
        // Esta operação é crítica e deve ser consistente.
        foreach (var payout in message.Payouts)
        {
            await _ledgerService.RecordTransactionAsync(
                paymentIntentId, // Parent transaction
                processingResult.AcquirerTransactionId,
                payout.RecipientId,
                payout.Amount
            );
        }

        // 5. Marcar evento como processado (com a falha de janela de inconsistência).
        await _cache.SetStringAsync(cacheKey, "processed", TimeSpan.FromHours(24));
    }
}
