"use client";

import { useState } from "react";
import {
  CheckoutErrorResponse,
  CheckoutRequest,
  CheckoutState,
  CheckoutSuccessResponse,
} from "@/types/checkout";
import { processCheckout } from "@/services/checkoutService";

export function useCheckout(onSuccess?: (data: CheckoutSuccessResponse) => void) {
  const [state, setState] = useState<CheckoutState>({ status: "idle" });

  const executeCheckout = async (request: CheckoutRequest) => {
    setState({ status: "submitting" });

    const result = await processCheckout(request);

    if (result.success) {
      setState({ status: "success", data: result.data });
      onSuccess?.(result.data);
    } else {
      setState({ status: "error", error: result.error });
    }

    return result;
  };

  const reset = () => {
    setState({ status: "idle" });
  };

  return {
    state,
    isSubmitting: state.status === "submitting",
    successData: state.status === "success" ? state.data : null,
    errorData: state.status === "error" ? state.error : null,
    executeCheckout,
    reset,
  };
}
