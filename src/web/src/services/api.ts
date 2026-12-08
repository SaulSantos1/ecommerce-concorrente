/**
 * Configuração centralizada de acesso às APIs do backend da Store.
 * Suporta configuração via variável de ambiente (ex.: NEXT_PUBLIC_STORE_API_URL).
 */
export const API_CONFIG = {
  baseUrl: process.env.NEXT_PUBLIC_STORE_API_URL || "http://localhost:5001",
  secureCheckoutUrl: process.env.NEXT_PUBLIC_SECURE_CHECKOUT_URL || "/checkout",
  pollingIntervalMs: 3000,
};

export class ApiError extends Error {
  constructor(
    public statusCode: number,
    public code: string,
    message: string,
    public details?: unknown
  ) {
    super(message);
    this.name = "ApiError";
  }
}
