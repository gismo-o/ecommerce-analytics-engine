import { File, Paths } from "expo-file-system";
import * as Sharing from "expo-sharing";

export async function savePackage(id: string, value: unknown): Promise<void> {
  if (!await Sharing.isAvailableAsync()) throw new Error("Bu cihazda dosya paylaşımı açılamadı. Bilgisayarından tekrar dene.");
  const file = new File(Paths.cache, `customer-data-${id}.json`);
  try { file.write(JSON.stringify(value, null, 2)); await Sharing.shareAsync(file.uri, { mimeType: "application/json" }); }
  finally { if (file.exists) file.delete(); }
}
