export interface Product {
  id: string;
  name: string;
  description: string;
  origin: string;
  notes: string;
  price: number;
  imageUrl: string;
  stockQuantity: number;
  isAvailable: boolean;
}

export type StockLevel = "available" | "low_stock" | "out_of_stock";

export function getStockLevel(stockQuantity: number): StockLevel {
  if (stockQuantity <= 0) return "out_of_stock";
  if (stockQuantity <= 3) return "low_stock";
  return "available";
}
