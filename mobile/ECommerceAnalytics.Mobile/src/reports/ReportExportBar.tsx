import React, { useState } from "react";
import { Platform, Pressable, StyleSheet, Text, View } from "react-native";
import Ionicons from "@expo/vector-icons/Ionicons";
import type { Report } from "../types";
import { downloadReportCsv, printReportSummary } from "./reportExport";

export function ReportExportBar({ report }: { report: Report }) {
  const [notice, setNotice] = useState("");

  function handleCsv() {
    if (Platform.OS !== "web") {
      setNotice("CSV indirme şu anda web sürümünde desteklenir.");
      return;
    }
    downloadReportCsv(report);
    setNotice("Excel uyumlu CSV indirildi.");
    setTimeout(() => setNotice(""), 2500);
  }

  function handlePrint() {
    if (Platform.OS !== "web") {
      setNotice("PDF / yazdırma şu anda web sürümünde desteklenir.");
      return;
    }
    printReportSummary(report);
  }

  return (
    <View style={s.wrap}>
      <View style={s.row}>
        <Pressable
          accessibilityRole="button"
          accessibilityLabel="Raporu Excel veya CSV olarak indir"
          onPress={handleCsv}
          style={s.btn}
        >
          <Ionicons name="download-outline" size={16} color="#087F72" />
          <Text style={s.btnText}>Excel / CSV indir</Text>
        </Pressable>
        <Pressable
          accessibilityRole="button"
          accessibilityLabel="Raporu PDF olarak yazdır"
          onPress={handlePrint}
          style={s.btn}
        >
          <Ionicons name="print-outline" size={16} color="#087F72" />
          <Text style={s.btnText}>PDF / Yazdır</Text>
        </Pressable>
      </View>
      {notice ? <Text style={s.notice}>{notice}</Text> : null}
    </View>
  );
}

const s = StyleSheet.create({
  wrap: { gap: 6 },
  row: { flexDirection: "row", gap: 10 },
  btn: {
    flex: 1,
    flexDirection: "row",
    alignItems: "center",
    justifyContent: "center",
    gap: 7,
    backgroundColor: "#FFFFFF",
    borderRadius: 14,
    borderWidth: 1,
    borderColor: "#E4ECEE",
    paddingVertical: 11,
    paddingHorizontal: 12,
  },
  btnText: {
    color: "#14233C",
    fontSize: 13,
    fontWeight: "700",
  },
  notice: {
    color: "#087F72",
    fontSize: 12,
    fontWeight: "600",
    textAlign: "center",
  },
});
