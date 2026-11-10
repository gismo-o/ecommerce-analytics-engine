import React, { createContext, useContext } from "react";
import { money } from "./data";
export const CurrencyContext = createContext("GBP");
export function useMoney() {
  const currency = useContext(CurrencyContext);
  return (value: number, compact = false) => money(value, compact, currency);
}
