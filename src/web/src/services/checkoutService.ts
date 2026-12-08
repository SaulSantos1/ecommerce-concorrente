import {
  CheckoutErrorResponse,
  CheckoutRequest,
  CheckoutSuccessResponse,
} from "@/types/checkout";
import { API_CONFIG } from "./api";

export type CheckoutExecutionResult =
  | { success: true; data: CheckoutSuccessResponse }
  | { success: false; error: CheckoutErrorResponse };

interface OrderStatusPollResponse {
  orderId: string;
  productId: string;
  quantity: number;
  totalAmount: number;
  customerName: string;
  customerEmail: string;
  status: string;
  isTerminal: boolean;
  version: number;
  failureReason?: string | null;
}

export async function processCheckout(
  request: CheckoutRequest,
  idempotencyKey?: string
): Promise<CheckoutExecutionResult> {
  try {
    const key =
      idempotencyKey ||
      (typeof crypto !== "undefined" && "randomUUID" in crypto
        ? crypto.randomUUID()
        : `idem-${Date.now()}-${Math.random().toString(36).slice(2)}`);

    const response = await fetch(`${API_CONFIG.baseUrl}/api/checkout/async`, {
      method: "POST",
      headers: {
        "Content-Type": "application/json",
        "Idempotency-Key": key,
        "X-Checkout-Mode": "async",
      },
      body: JSON.stringify(request),
    });

    const data = await response.json();

    // Fatia 3 (Marco 2): Resposta 202 Accepted com acompanhamento assíncrono em GET /api/orders/{id} (RNF03 <= 3s)
    if (response.status === 202 && data.orderId) {
      const orderId: string = data.orderId;
      const productName: string = data.productName || "Café Especial";

      for (let attempt = 0; attempt < 25; attempt++) {
        await new Promise((resolve) => setTimeout(resolve, 200));

        const statusRes = await fetch(
          `${API_CONFIG.baseUrl}/api/orders/${orderId}`,
          { headers: { Accept: "application/json" } }
        );

        if (!statusRes.ok) continue;

        const orderStatus = (await statusRes.json()) as OrderStatusPollResponse;
        if (!orderStatus.isTerminal) continue;

        if (orderStatus.status === "Confirmed") {
          return {
            success: true,
            data: {
              orderId: orderStatus.orderId,
              status: orderStatus.status,
              productId: orderStatus.productId,
              productName,
              totalAmount: orderStatus.totalAmount,
              transactionId: `outbox_v${orderStatus.version}_${orderStatus.orderId.slice(0, 8)}`,
              message:
                "Compra confirmada com sucesso após reserva na fila particionada!",
            },
          };
        }

        if (orderStatus.status === "RejectedOutOfStock") {
          return {
            success: false,
            error: {
              code: "OUT_OF_STOCK",
              message:
                orderStatus.failureReason ||
                `Estoque esgotado para o produto '${productName}'.`,
              productId: orderStatus.productId,
              orderId: orderStatus.orderId,
            },
          };
        }

        return {
          success: false,
          error: {
            code: "PAYMENT_REJECTED",
            message:
              orderStatus.failureReason ||
              "Pagamento recusado pelo gateway. Reserva liberada por compensação (RN06).",
            productId: orderStatus.productId,
            orderId: orderStatus.orderId,
          },
        };
      }
    }

    if (response.ok) {
      return {
        success: true,
        data: data as CheckoutSuccessResponse,
      };
    }

    return {
      success: false,
      error: data as CheckoutErrorResponse,
    };
  } catch {
    return {
      success: false,
      error: {
        code: "NETWORK_ERROR",
        message:
          "Não foi possível conectar ao servidor de pagamentos/loja. Verifique se a Store.API está ativa.",
      },
    };
  }
}
