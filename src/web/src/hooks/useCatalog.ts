"use client";

import { useEffect, useState, useTransition } from "react";
import { Product } from "@/types/catalog";
import { FALLBACK_PRODUCTS, fetchCatalog } from "@/services/catalogService";
import { API_CONFIG } from "@/services/api";

export function useCatalog() {
  const [products, setProducts] = useState<Product[]>(FALLBACK_PRODUCTS);
  const [isBackendConnected, setIsBackendConnected] = useState<boolean | null>(null);
  const [isLoading, setIsLoading] = useState(false);
  const [, startTransition] = useTransition();

  const refresh = async () => {
    setIsLoading(true);
    try {
      const { products: data, isLive } = await fetchCatalog();
      startTransition(() => {
        setProducts(data);
        setIsBackendConnected(isLive);
      });
    } finally {
      setIsLoading(false);
    }
  };

  useEffect(() => {
    refresh();
    const interval = setInterval(refresh, API_CONFIG.pollingIntervalMs);
    return () => clearInterval(interval);
  }, []);

  return {
    products,
    isBackendConnected,
    isLoading,
    refresh,
  };
}
