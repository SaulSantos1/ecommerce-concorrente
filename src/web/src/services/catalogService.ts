import { Product } from "@/types/catalog";
import { API_CONFIG } from "./api";

export const FALLBACK_PRODUCTS: Product[] = [
  {
    id: "11111111-1111-1111-1111-111111111111",
    name: "Serra do Caparaó",
    description: "Café especial com notas marcantes de caramelo, cacau e frutas amarelas.",
    origin: "Espírito Santo · 250g",
    notes: "Caramelo, cacau e frutas amarelas",
    price: 48.0,
    imageUrl:
      "https://images.unsplash.com/photo-1696568720409-fd8d89eafa1d?auto=format&fit=crop&w=1000&q=85",
    stockQuantity: 10,
    isAvailable: true,
  },
  {
    id: "22222222-2222-2222-2222-222222222222",
    name: "Mantiqueira",
    description: "Corpo aveludado com doçura persistente de mel e chocolate ao leite.",
    origin: "Minas Gerais · 250g",
    notes: "Mel, castanha e chocolate ao leite",
    price: 52.0,
    imageUrl:
      "https://images.unsplash.com/photo-1696568720340-511ebe9c838d?auto=format&fit=crop&w=1000&q=85",
    stockQuantity: 5,
    isAvailable: true,
  },
  {
    id: "33333333-3333-3333-3333-333333333333",
    name: "Chapada Diamantina",
    description: "Acidez brilhante e notas complexas de rapadura, laranja e especiarias.",
    origin: "Bahia · 250g",
    notes: "Rapadura, laranja e especiarias",
    price: 56.0,
    imageUrl:
      "https://images.unsplash.com/photo-1585849603483-3801c6ff7a1d?auto=format&fit=crop&w=1000&q=85",
    stockQuantity: 2,
    isAvailable: true,
  },
];

export async function fetchCatalog(): Promise<{ products: Product[]; isLive: boolean }> {
  try {
    const response = await fetch(`${API_CONFIG.baseUrl}/api/catalog`, {
      cache: "no-store",
    });

    if (!response.ok) {
      return { products: FALLBACK_PRODUCTS, isLive: false };
    }

    const products: Product[] = await response.json();
    return { products, isLive: true };
  } catch {
    return { products: FALLBACK_PRODUCTS, isLive: false };
  }
}

export async function fetchProductById(id: string): Promise<Product | null> {
  try {
    const response = await fetch(`${API_CONFIG.baseUrl}/api/catalog/${id}`, {
      cache: "no-store",
    });

    if (response.ok) {
      return await response.json();
    }

    return FALLBACK_PRODUCTS.find((p) => p.id === id) || null;
  } catch {
    return FALLBACK_PRODUCTS.find((p) => p.id === id) || null;
  }
}
