export type PaymentMethodType = "Card" | "Pix" | "Boleto";

export interface CheckoutRequest {
  productId: string;
  customerName: string;
  customerEmail: string;
  paymentMethod?: PaymentMethodType;
  paymentToken?: string;
}

export interface CheckoutSuccessResponse {
  orderId: string;
  status: string;
  productId: string;
  productName: string;
  totalAmount: number;
  transactionId: string;
  message: string;
  paymentMethod?: PaymentMethodType | string;
}

export type CheckoutErrorCode =
  | "OUT_OF_STOCK"
  | "PAYMENT_REJECTED"
  | "PRODUCT_NOT_FOUND"
  | "INVALID_REQUEST"
  | "NETWORK_ERROR";

export interface CheckoutErrorResponse {
  code: CheckoutErrorCode | string;
  message: string;
  productId?: string;
  orderId?: string;
}

export type CheckoutState =
  | { status: "idle" }
  | { status: "submitting" }
  | { status: "success"; data: CheckoutSuccessResponse }
  | { status: "error"; error: CheckoutErrorResponse };
