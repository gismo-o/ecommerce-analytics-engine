export async function savePackage(id: string, value: unknown): Promise<void> {
  const url = URL.createObjectURL(new Blob([JSON.stringify(value, null, 2)], { type: "application/json" }));
  try {
    const link = document.createElement("a"); link.href = url; link.download = `customer-data-${id}.json`; link.click();
  } finally { setTimeout(() => URL.revokeObjectURL(url), 1000); }
}
