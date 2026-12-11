import { ProductTaxDetails } from "./src/stores/finance/ProductTaxDetails";
import { StoreInsightSummary } from "./src/stores/reports/StoreInsightSummary";
import { ReportExportBar } from "./src/reports/ReportExportBar";
import { computePeriodDelta } from "./src/reports/reportExport";
import React, { useEffect, useMemo, useState } from "react";
import {
  ActivityIndicator,
  Linking,
  Modal,
  Platform,
  Pressable,
  RefreshControl,
  ScrollView,
  StyleSheet,
  Text,
  TextInput,
  View,
  useWindowDimensions,
} from "react-native";
import { SafeAreaProvider, SafeAreaView } from "react-native-safe-area-context";
import { StatusBar } from "expo-status-bar";
import { LinearGradient } from "expo-linear-gradient";
import Ionicons from "@expo/vector-icons/Ionicons";
import Svg, {
  Circle,
  Defs,
  LinearGradient as SvgGradient,
  Line,
  Path,
  Stop,
} from "react-native-svg";
import snapshots from "./src/data/snapshots.json";
import type { Customer, Dataset, Manifest, Product, Report } from "./src/types";
import {
  count,
  loadRemote,
  monthName,
  normalizeApiUrl,
  segmentNames,
} from "./src/data";

import { CurrencyContext, useMoney } from "./src/currency";
import { storeConnectionReturn } from "./src/stores/connections/links";
import { StoreWorkspace } from "./src/stores/StoreWorkspace";
import { AccountLinkScreen } from "./src/accounts/AccountLinkScreen";
import {
  accountWebOrigin,
  parseAccountLink,
  type AccountLink,
} from "./src/accounts/links";
import {
  LegalModal,
  parseLegalHash,
  type LegalPageKey,
} from "./src/legal/LegalPages";

const bundled = snapshots as unknown as Dataset;
const C = {
  ink: "#14233C",
  muted: "#718198",
  teal: "#087F72",
  mint: "#DFF4EC",
  blue: "#4A6CF7",
  bg: "#F4F7FB",
  line: "#E8EDF4",
  white: "#FFFFFF",
  amber: "#A86723",
  amberBg: "#FFF3E3",
};
type IconName = React.ComponentProps<typeof Ionicons>["name"];
type Tab = "overview" | "products" | "customers" | "source";
const tabs: { key: Tab; label: string; icon: IconName }[] = [
  { key: "overview", label: "Genel bakış", icon: "grid-outline" },
  { key: "products", label: "Ürünler", icon: "cube-outline" },
  { key: "customers", label: "Müşteriler", icon: "people-outline" },
  { key: "source", label: "Veri", icon: "layers-outline" },
];

function Icon({
  name,
  color = C.ink,
  size = 20,
}: {
  name: IconName;
  color?: string;
  size?: number;
}) {
  return <Ionicons name={name} size={size} color={color} />;
}
function Pill({
  children,
  dark = false,
}: {
  children: React.ReactNode;
  dark?: boolean;
}) {
  return (
    <View style={[s.pill, dark && { backgroundColor: "#FFFFFF19" }]}>
      <Text style={[s.pillText, dark && { color: "#B7F5DE" }]}>{children}</Text>
    </View>
  );
}
function SectionTitle({ title, detail }: { title: string; detail?: string }) {
  return (
    <View style={s.sectionTitle}>
      <Text style={s.h2}>{title}</Text>
      {detail && <Text style={s.caption}>{detail}</Text>}
    </View>
  );
}
function Empty({ text }: { text: string }) {
  return (
    <View style={s.empty}>
      <Icon name="search-outline" color={C.muted} size={30} />
      <Text style={s.body}>{text}</Text>
    </View>
  );
}

type TrendGranularity = "monthly" | "weekly" | "daily";
type TrendPoint = { label: string; shortLabel: string; netSales: number };

function buildTrendSeries(
  daily: Report["daily"],
  granularity: TrendGranularity,
): TrendPoint[] {
  if (granularity === "daily") {
    return daily.map((d) => ({
      label: d.date.split("-").reverse().join("."),
      shortLabel: d.date.slice(8, 10) + "." + d.date.slice(5, 7),
      netSales: d.netSales,
    }));
  }
  if (granularity === "monthly") {
    const grouped = new Map<string, number>();
    for (const d of daily) {
      const ym = d.date.slice(0, 7);
      grouped.set(ym, (grouped.get(ym) ?? 0) + d.netSales);
    }
    return Array.from(grouped.entries()).map(([ym, total]) => {
      const full = monthName(ym);
      const parts = full.split(" ");
      return {
        label: full,
        shortLabel: `${parts[0].slice(0, 3)} ${parts[1]?.slice(2) ?? ""}`.trim(),
        netSales: total,
      };
    });
  }
  // Haftalık (7 günlük bloklar)
  const buckets: TrendPoint[] = [];
  for (let i = 0; i < daily.length; i += 7) {
    const slice = daily.slice(i, i + 7);
    const first = slice[0].date.split("-").reverse().join(".");
    const last = slice[slice.length - 1].date.split("-").reverse().join(".");
    const sum = slice.reduce((acc, d) => acc + d.netSales, 0);
    buckets.push({
      label: first === last ? first : `${first} – ${last}`,
      shortLabel: `${slice[0].date.slice(8, 10)}.${slice[0].date.slice(5, 7)}`,
      netSales: sum,
    });
  }
  return buckets;
}

function buildSmoothPath(pts: { x: number; y: number }[]): string {
  if (pts.length === 0) return "";
  if (pts.length === 1) return `M${pts[0].x.toFixed(2)},${pts[0].y.toFixed(2)}`;
  let d = `M${pts[0].x.toFixed(2)},${pts[0].y.toFixed(2)}`;
  for (let i = 0; i < pts.length - 1; i++) {
    const p0 = pts[Math.max(0, i - 1)];
    const p1 = pts[i];
    const p2 = pts[i + 1];
    const p3 = pts[Math.min(pts.length - 1, i + 2)];
    const cp1x = p1.x + (p2.x - p0.x) / 6;
    const cp1y = p1.y + (p2.y - p0.y) / 6;
    const cp2x = p2.x - (p3.x - p1.x) / 6;
    const cp2y = p2.y - (p3.y - p1.y) / 6;
    d += ` C${cp1x.toFixed(2)},${cp1y.toFixed(2)} ${cp2x.toFixed(2)},${cp2y.toFixed(2)} ${p2.x.toFixed(2)},${p2.y.toFixed(2)}`;
  }
  return d;
}

function Trend({ report }: { report: Report }) {
  const money = useMoney();
  const { width } = useWindowDimensions();
  const chartWidth = Math.min(width, 480) - 84;
  const h = 166;
  const padX = 8;
  const padTop = 18;
  const padBottom = 14;
  const isLongRange = report.daily.length > 45;
  const [granularity, setGranularity] = useState<TrendGranularity>(
    isLongRange ? "monthly" : "daily",
  );
  const [selected, setSelected] = useState<number | null>(null);

  useEffect(() => {
    setGranularity(report.daily.length > 45 ? "monthly" : "daily");
    setSelected(null);
  }, [report.period, report.daily.length]);

  const series = useMemo(
    () => buildTrendSeries(report.daily, granularity),
    [report.daily, granularity],
  );
  const values = series.map((p) => p.netSales);
  const min = Math.min(0, ...values);
  const max = Math.max(1, ...values);
  const avg =
    values.reduce((acc, v) => acc + v, 0) / Math.max(1, values.length);
  const peakIdx = values.reduce(
    (best, v, idx) => (v > values[best] ? idx : best),
    0,
  );

  const innerWidth = Math.max(1, chartWidth - padX * 2);
  const pts = values.map((v, i) => ({
    x:
      values.length === 1
        ? chartWidth / 2
        : padX + (i / (values.length - 1)) * innerWidth,
    y:
      padTop +
      ((max - v) / Math.max(1, max - min)) * (h - padTop - padBottom),
  }));

  const line =
    granularity === "daily" && values.length > 45
      ? pts
          .map((p, i) => `${i ? "L" : "M"}${p.x.toFixed(2)},${p.y.toFixed(2)}`)
          .join(" ")
      : buildSmoothPath(pts);

  const zeroY =
    padTop + (max / Math.max(1, max - min)) * (h - padTop - padBottom);
  const avgY =
    padTop +
    ((max - avg) / Math.max(1, max - min)) * (h - padTop - padBottom);
  const area =
    pts.length > 1
      ? `${line} L${pts[pts.length - 1].x.toFixed(2)},${zeroY.toFixed(2)} L${pts[0].x.toFixed(2)},${zeroY.toFixed(2)} Z`
      : "";

  const active =
    selected !== null && selected < series.length ? series[selected] : null;
  const peak = series[peakIdx];
  const avgLabel =
    granularity === "monthly"
      ? "Aylık ort."
      : granularity === "weekly"
        ? "Haftalık ort."
        : "Günlük ort.";

  function pickAtX(locationX: number) {
    if (series.length === 0) return;
    const idx = Math.max(
      0,
      Math.min(
        series.length - 1,
        Math.round((locationX / Math.max(1, chartWidth)) * (series.length - 1)),
      ),
    );
    setSelected(idx);
  }

  const showDots = series.length <= 24;
  const middleIdx = Math.floor(series.length / 2);

  return (
    <View style={s.card}>
      <SectionTitle
        title="Satış eğilimi"
        detail={`Net satış · ${report.currency}`}
      />
      <View style={s.trendToggleRow}>
        {(
          isLongRange
            ? ([
                ["monthly", "Aylık"],
                ["weekly", "Haftalık"],
                ["daily", "Günlük"],
              ] as const)
            : ([
                ["daily", "Günlük"],
                ["weekly", "Haftalık"],
              ] as const)
        ).map(([key, label]) => (
          <Pressable
            key={key}
            onPress={() => {
              setGranularity(key);
              setSelected(null);
            }}
            style={[
              s.trendToggleBtn,
              granularity === key && s.trendToggleBtnActive,
            ]}
          >
            <Text
              style={[
                s.trendToggleText,
                granularity === key && s.trendToggleTextActive,
              ]}
            >
              {label}
            </Text>
          </Pressable>
        ))}
      </View>
      <View style={s.chartTop}>
        <View style={s.flex}>
          <Text style={s.caption}>
            {active
              ? active.label
              : granularity === "monthly"
                ? "Dönem toplamı (aylık görünüm)"
                : granularity === "weekly"
                  ? "Dönem toplamı (haftalık görünüm)"
                  : "Dönem toplamı (günlük görünüm)"}
          </Text>
          <Text style={s.chartValue}>
            {active
              ? money(active.netSales)
              : money(report.summary.netSales, true)}
          </Text>
        </View>
        {active ? (
          <Pressable
            onPress={() => setSelected(null)}
            style={s.trendResetBadge}
          >
            <Text style={s.trendResetText}>Tümüne dön ×</Text>
          </Pressable>
        ) : (
          <View style={s.trendAvgBadge}>
            <View style={s.dot} />
            <Text style={s.trendAvgText}>
              {avgLabel} {money(avg, true)}
            </Text>
          </View>
        )}
      </View>
      <View style={s.chartWrap}>
        <View style={s.chartYLabels}>
          <Text style={s.chartYText}>{money(max, true)}</Text>
          <Text style={s.chartYText}>Ort. {money(avg, true)}</Text>
        </View>
        <Pressable
          onPress={(e) => pickAtX(e.nativeEvent.locationX)}
          onTouchStart={(e) => pickAtX(e.nativeEvent.locationX)}
          onTouchMove={(e) => pickAtX(e.nativeEvent.locationX)}
          accessibilityLabel="Satış eğilimi grafiği. Bir noktaya dokunarak değerini görüntüleyin."
        >
          <Svg width={chartWidth} height={h}>
            <Defs>
              <SvgGradient id="fill" x1="0" y1="0" x2="0" y2="1">
                <Stop offset="0" stopColor="#0C9B80" stopOpacity="0.28" />
                <Stop offset="0.7" stopColor="#19AE8C" stopOpacity="0.08" />
                <Stop offset="1" stopColor="#19AE8C" stopOpacity="0.0" />
              </SvgGradient>
            </Defs>
            {[padTop, (padTop + zeroY) / 2, zeroY].map((y, idx) => (
              <Line
                key={idx}
                x1="0"
                x2={chartWidth}
                y1={y}
                y2={y}
                stroke={C.line}
                strokeDasharray="4 5"
              />
            ))}
            {/* Ortalama referans çizgisi */}
            <Line
              x1="0"
              x2={chartWidth}
              y1={avgY}
              y2={avgY}
              stroke="#087F72"
              strokeOpacity="0.35"
              strokeWidth="1.2"
              strokeDasharray="5 4"
            />
            {area ? <Path d={area} fill="url(#fill)" /> : null}
            {line ? (
              <Path
                d={line}
                stroke="#087F72"
                strokeWidth={granularity === "daily" && values.length > 45 ? 1.8 : 2.6}
                fill="none"
                strokeLinecap="round"
                strokeLinejoin="round"
              />
            ) : null}
            {showDots &&
              pts.map((pt, idx) => {
                const isPeak = idx === peakIdx && selected === null;
                const isSelected = idx === selected;
                return (
                  <Circle
                    key={idx}
                    cx={pt.x}
                    cy={pt.y}
                    r={isSelected ? 5.5 : isPeak ? 4.5 : 3}
                    fill={isSelected || isPeak ? C.teal : C.white}
                    stroke={C.teal}
                    strokeWidth={isSelected ? 2.5 : 2}
                  />
                );
              })}
            {selected !== null && pts[selected] && (
              <>
                <Line
                  x1={pts[selected].x}
                  x2={pts[selected].x}
                  y1={padTop}
                  y2={zeroY}
                  stroke="#087F72"
                  strokeOpacity="0.45"
                  strokeDasharray="3 4"
                />
                <Circle
                  cx={pts[selected].x}
                  cy={pts[selected].y}
                  r="5.5"
                  fill={C.teal}
                  stroke="white"
                  strokeWidth="2.5"
                />
              </>
            )}
          </Svg>
        </Pressable>
      </View>
      <View style={s.chartAxis}>
        <Text style={s.caption}>{series[0]?.shortLabel ?? ""}</Text>
        {series.length > 4 && (
          <Text style={s.caption}>{series[middleIdx]?.shortLabel ?? ""}</Text>
        )}
        <Text style={s.caption}>{series.at(-1)?.shortLabel ?? ""}</Text>
      </View>
      {peak && (
        <View style={s.trendStatsRow}>
          <View style={s.trendStatBox}>
            <Text style={s.trendStatLabel}>ZİRVE DÖNEM</Text>
            <Text style={s.trendStatValue} numberOfLines={1}>
              {peak.label}
            </Text>
            <Text style={s.trendStatSub}>{money(peak.netSales, true)}</Text>
          </View>
          <View style={s.trendStatDivider} />
          <View style={s.trendStatBox}>
            <Text style={s.trendStatLabel}>{avgLabel.toUpperCase()}</Text>
            <Text style={s.trendStatValue}>{money(avg, true)}</Text>
            <Text style={s.trendStatSub}>{series.length} dönem noktası</Text>
          </View>
        </View>
      )}
    </View>
  );
}

function Overview({
  report,
  previousReport,
  onProducts,
}: {
  report: Report;
  previousReport?: Report | null;
  onProducts: () => void;
}) {
  const money = useMoney();
  const m = report.summary;
  const delta = useMemo(
    () => computePeriodDelta(report, previousReport),
    [report, previousReport],
  );
  return (
    <>
      <LinearGradient
        colors={["#152F43", "#103E45"]}
        start={{ x: 0, y: 0 }}
        end={{ x: 1, y: 1 }}
        style={s.hero}
      >
        <View style={s.rowBetween}>
          <Text style={s.heroCaption}>{m.taxes ? "VERGİ HARİÇ KASAYA GİREN NET SATIŞ" : "KASAYA GİREN NET SATIŞ"}</Text>
          <View style={s.heroIcon}>
            <Icon name="analytics-outline" color="#82E6C9" size={23} />
          </View>
        </View>
        <Text style={s.heroValue} adjustsFontSizeToFit numberOfLines={1}>
          {money(m.netSales)}
        </Text>
        {delta ? (
          <View
            style={[
              s.heroDeltaPill,
              delta.positive ? s.heroDeltaPos : s.heroDeltaNeg,
            ]}
          >
            <Text
              style={[
                s.heroDeltaText,
                delta.positive ? s.heroDeltaTextPos : s.heroDeltaTextNeg,
              ]}
            >
              {delta.positive ? "↗" : "↘"} {delta.formatted} · {delta.label}
            </Text>
          </View>
        ) : null}
        <Text style={s.heroSub}>
          {report.storeId
            ? "Toplam satıştan iadeler düşüldü"
            : "Toplam satıştan iptal ve iadeler düşüldü"}
        </Text>
        <View style={s.heroDivider} />
        <View style={s.rowBetween}>
          <View>
            <Text style={s.heroSmall}>Toplam satış</Text>
            <Text style={s.heroDetail}>{money(m.grossSales, true)}</Text>
          </View>
          <View>
            <Text style={s.heroSmall}>
              {report.storeId ? "İadeler" : "İptal / iade"}
            </Text>
            <Text style={s.heroDetail}>{money(m.credits, true)}</Text>
          </View>
          <Pill dark>{report.currency}</Pill>
        </View>
      </LinearGradient>
      <ReportExportBar report={report} />
      {m.taxes ? <ProductTaxDetails taxes={m.taxes} formatMoney={money} /> : null}
      <View style={s.kpiGrid}>
        {[
          {
            label: report.storeId ? "Tamamlanan sipariş" : "Satış faturası",
            value: count(m.invoiceCount),
            icon: "receipt-outline" as IconName,
            tint: "#EDF1FF",
            color: C.blue,
          },
          {
            label: "Alışveriş yapan müşteri",
            value: count(m.customerCount),
            icon: "people-outline" as IconName,
            tint: C.mint,
            color: C.teal,
          },
          {
            label: "Satılan ürün adedi",
            value: count(m.unitsSold),
            icon: "bag-handle-outline" as IconName,
            tint: "#FFF3E6",
            color: "#BD7B2F",
          },
          {
            label: report.storeId ? "Sepet ortalaması" : "Ortalama fatura",
            value: money(m.averageInvoice),
            icon: "wallet-outline" as IconName,
            tint: "#F0EDFC",
            color: "#8164C8",
          },
        ].map((k) => (
          <View style={s.kpi} key={k.label}>
            <View style={[s.kpiIcon, { backgroundColor: k.tint }]}>
              <Icon name={k.icon} color={k.color} size={19} />
            </View>
            <Text style={s.kpiValue} numberOfLines={1} adjustsFontSizeToFit>
              {k.value}
            </Text>
            <Text style={s.caption}>{k.label}</Text>
          </View>
        ))}
      </View>
      <StoreInsightSummary report={report} formatMoney={money} />
      <Trend report={report} />
      <View style={s.card}>
        <View style={s.rowBetween}>
          <Text style={s.h2}>En çok kazandıran ürünler</Text>
          <Pressable
            accessibilityRole="button"
            accessibilityLabel="Tüm ürünleri göster"
            onPress={onProducts}
          >
            <Text style={s.textLink}>
              Tümünü gör <Ionicons name="arrow-forward" size={13} />
            </Text>
          </Pressable>
        </View>
        {report.products.slice(0, 3).map((p, i) => {
          const share = m.netSales > 0 ? Math.min(100, Math.round((p.netSales / m.netSales) * 100)) : 0;
          const topNet = Math.max(1, report.products[0]?.netSales ?? 1);
          const barWidth = Math.max(8, Math.min(100, Math.round((Math.max(0, p.netSales) / topNet) * 100)));
          return (
            <View key={p.sku} style={{ gap: 6 }}>
              <View style={s.miniProduct}>
                <View
                  style={[
                    s.productIcon,
                    { backgroundColor: ["#E8F3F0", "#F0ECFA", "#FFF1E6"][i] },
                  ]}
                >
                  <Icon
                    name="cube-outline"
                    size={20}
                    color={i === 1 ? "#8A70BF" : C.teal}
                  />
                </View>
                <View style={s.flex}>
                  <Text style={s.productName} numberOfLines={1}>
                    {p.name}
                  </Text>
                  <Text style={s.caption}>
                    {count(p.unitsSold)} adet · ciro payı %{share}
                  </Text>
                </View>
                <Text style={s.listValue}>{money(p.netSales, true)}</Text>
              </View>
              <View style={s.barTrack}>
                <View style={[s.barFill, { width: `${barWidth}%`, backgroundColor: i === 0 ? C.teal : "#8DC9BA" }]} />
              </View>
            </View>
          );
        })}
      </View>
      {report.countries.length > 0 && (
        <View style={s.card}>
          <SectionTitle title="Satışların coğrafyası" detail="Net satış" />
          {report.countries.slice(0, 5).map((c, i) => (
            <View key={c.name} style={s.countryRow}>
              <View style={s.rowBetween}>
                <Text style={s.body}>{c.name}</Text>
                <Text style={s.listValue}>{money(c.netSales, true)}</Text>
              </View>
              <View style={s.barTrack}>
                <View
                  style={[
                    s.barFill,
                    {
                      width: `${(Math.max(0, c.netSales) / Math.max(1, report.countries[0]?.netSales)) * 100}%`,
                      backgroundColor: i ? "#98CFC1" : C.teal,
                    },
                  ]}
                />
              </View>
            </View>
          ))}
        </View>
      )}
    </>
  );
}

function ProductList({
  report,
  onSelect,
}: {
  report: Report;
  onSelect: (p: Product) => void;
}) {
  const money = useMoney();
  const [search, setSearch] = useState("");
  const [metric, setMetric] = useState<"netSales" | "unitsSold">("netSales");
  const [quickFilter, setQuickFilter] = useState<"top10" | "top25" | "all" | "low">("top10");
  const [page, setPage] = useState(1);
  const pageSize = 15;

  const baseList = useMemo(
    () =>
      (metric === "unitsSold" ? report.productsByUnits ?? report.products : report.products)
        .filter((p) =>
          `${p.name} ${p.sku}`
            .toLocaleLowerCase("tr")
            .includes(search.toLocaleLowerCase("tr")),
        )
        .sort((a, b) =>
          quickFilter === "low"
            ? a[metric] - b[metric] || (a.sku < b.sku ? -1 : a.sku > b.sku ? 1 : 0)
            : b[metric] - a[metric] || (a.sku < b.sku ? -1 : a.sku > b.sku ? 1 : 0),
        ),
    [report, search, metric, quickFilter],
  );

  // Filtre veya arama değiştiğinde 1. sayfaya dön
  useEffect(() => {
    setPage(1);
  }, [search, metric, quickFilter, report.period]);

  const trimmed = useMemo(() => {
    if (search.trim()) return baseList;
    if (quickFilter === "top10") return baseList.slice(0, 10);
    if (quickFilter === "top25") return baseList.slice(0, 25);
    return baseList;
  }, [baseList, quickFilter, search]);

  const totalPages = Math.max(1, Math.ceil(trimmed.length / pageSize));
  const safePage = Math.min(page, totalPages);
  const startIndex = (safePage - 1) * pageSize;
  const visibleItems = trimmed.slice(startIndex, startIndex + pageSize);

  const maxMetricValue = useMemo(
    () => Math.max(1, ...baseList.map((p) => Math.max(0, p[metric]))),
    [baseList, metric],
  );

  const top10Share = useMemo(() => {
    if (report.summary.netSales <= 0) return 0;
    const top10Sum = report.products
      .slice(0, 10)
      .reduce((acc, p) => acc + Math.max(0, p.netSales), 0);
    return Math.min(100, Math.round((top10Sum / report.summary.netSales) * 100));
  }, [report]);

  const starProduct = report.products[0];

  return (
    <>
      {starProduct && (
        <View style={s.quickSummaryCard}>
          <View style={s.quickSummaryItem}>
            <Text style={s.quickSummaryLabel}>EN ÇOK SATAN</Text>
            <Text style={s.quickSummaryTitle} numberOfLines={1}>
              {starProduct.name}
            </Text>
            <Text style={s.caption}>{money(starProduct.netSales, true)}</Text>
          </View>
          <View style={s.quickSummaryDivider} />
          <View style={s.quickSummaryStat}>
            <Text style={s.quickSummaryLabel}>İLK 10 PAYI</Text>
            <Text style={s.quickSummaryBig}>%{top10Share}</Text>
            <Text style={s.caption}>{baseList.length} ürün</Text>
          </View>
        </View>
      )}
      <View style={s.search}>
        <Icon name="search-outline" color={C.muted} />
        <TextInput
          style={s.searchInput}
          placeholder="Ürün adı veya kodu ara"
          placeholderTextColor={C.muted}
          value={search}
          onChangeText={setSearch}
          accessibilityLabel="Ürünler içinde ara"
        />
        {search.length > 0 && (
          <Pressable
            onPress={() => setSearch("")}
            accessibilityRole="button"
            accessibilityLabel="Aramayı temizle"
            style={s.clearBtn}
          >
            <Icon name="close-circle" size={18} color={C.muted} />
          </Pressable>
        )}
      </View>
      <View style={s.switchRow}>
        {(["netSales", "unitsSold"] as const).map((key) => (
          <Pressable
            key={key}
            style={[s.switchButton, metric === key && s.switchActive]}
            onPress={() => setMetric(key)}
          >
            <Text style={[s.switchText, metric === key && s.switchTextActive]}>
              {key === "netSales" ? "Net satışa göre" : "Adede göre"}
            </Text>
          </Pressable>
        ))}
      </View>
      <ScrollView
        horizontal
        showsHorizontalScrollIndicator={false}
        contentContainerStyle={s.filterChips}
      >
        {(
          [
            ["top10", "İlk 10"],
            ["top25", "İlk 25"],
            ["all", `Tümü (${baseList.length})`],
            ["low", "En az satanlar"],
          ] as const
        ).map(([key, label]) => (
          <Pressable
            key={key}
            onPress={() => setQuickFilter(key)}
            style={[s.filterChip, quickFilter === key && s.filterSelected]}
          >
            <Text style={[s.chipText, quickFilter === key && { color: "white" }]}>
              {label}
            </Text>
          </Pressable>
        ))}
      </ScrollView>
      <Text style={s.subtle}>
        {trimmed.length === 0
          ? "Sonuç bulunamadı"
          : `${startIndex + 1}–${startIndex + visibleItems.length} arası gösteriliyor (toplam ${trimmed.length} ürün)`}
      </Text>
      <View style={s.card}>
        {visibleItems.length === 0 ? (
          <Empty text="Aramana uygun ürün bulunamadı." />
        ) : (
          visibleItems.map((p, idx) => {
            const rankNumber = startIndex + idx + 1;
            const revenueShare =
              report.summary.netSales > 0
                ? Math.min(100, Math.round((p.netSales / report.summary.netSales) * 100))
                : 0;
            const barPercent = Math.max(
              6,
              Math.min(100, Math.round((Math.max(0, p[metric]) / maxMetricValue) * 100)),
            );
            const isTopThree = quickFilter !== "low" && rankNumber <= 3;
            return (
              <Pressable
                key={p.sku}
                style={s.productRow}
                onPress={() => onSelect(p)}
                accessibilityRole="button"
                accessibilityLabel={`${p.name}, ${money(p.netSales)}`}
              >
                <View style={[s.rankBadge, isTopThree && s.rankBadgeTop]}>
                  <Text style={[s.rankBadgeText, isTopThree && s.rankBadgeTextTop]}>
                    {String(rankNumber).padStart(2, "0")}
                  </Text>
                </View>
                <View style={s.flex}>
                  <Text style={s.productName} numberOfLines={2}>
                    {p.name}
                  </Text>
                  <Text style={s.caption}>
                    {count(p.unitsSold)} adet · ciro payı %{revenueShare}
                  </Text>
                  <View style={[s.barTrack, { marginTop: 5 }]}>
                    <View
                      style={[
                        s.barFill,
                        {
                          width: `${barPercent}%`,
                          backgroundColor: isTopThree ? C.teal : "#8DC9BA",
                        },
                      ]}
                    />
                  </View>
                </View>
                <View style={s.alignEnd}>
                  <Text style={s.listValue}>{money(p.netSales, true)}</Text>
                  <Icon name="chevron-forward" size={15} color="#A8B3C2" />
                </View>
              </Pressable>
            );
          })
        )}
      </View>
      {totalPages > 1 && (
        <View style={s.pagerRow}>
          <Pressable
            disabled={safePage <= 1}
            onPress={() => setPage((prev) => Math.max(1, prev - 1))}
            style={[s.pagerBtn, safePage <= 1 && s.pagerBtnDisabled]}
            accessibilityRole="button"
          >
            <Text style={[s.pagerBtnText, safePage <= 1 && s.pagerBtnTextDisabled]}>
              ← Önceki
            </Text>
          </Pressable>
          <Text style={s.pagerInfo}>
            Sayfa {safePage} / {totalPages}
          </Text>
          <Pressable
            disabled={safePage >= totalPages}
            onPress={() => setPage((prev) => Math.min(totalPages, prev + 1))}
            style={[s.pagerBtn, safePage >= totalPages && s.pagerBtnDisabled]}
            accessibilityRole="button"
          >
            <Text style={[s.pagerBtnText, safePage >= totalPages && s.pagerBtnTextDisabled]}>
              Sonraki →
            </Text>
          </Pressable>
        </View>
      )}
    </>
  );
}

function Customers({
  report,
  onSelect,
}: {
  report: Report;
  onSelect: (c: Customer) => void;
}) {
  const money = useMoney();
  const [view, setView] = useState<"rfm" | "cohorts">("rfm");
  const [segment, setSegment] = useState("all");
  const [search, setSearch] = useState("");
  const [page, setPage] = useState(1);
  const pageSize = 15;
  const partial = report.source != null;
  const selectedGroup = partial ? undefined : report.segments.find(group => group.key === segment);
  const totalCustomers = selectedGroup?.count ?? report.summary.customerCount;
  const allCustomers = selectedGroup?.customers ?? report.customers.filter(
    (c) => !selectedGroup || c.segment === selectedGroup.key,
  );
  const customers = useMemo(
    () =>
      allCustomers.filter((c) =>
        `${c.id} ${c.country ?? ""}`
          .toLocaleLowerCase("tr")
          .includes(search.toLocaleLowerCase("tr")),
      ),
    [allCustomers, search],
  );
  useEffect(() => {
    setPage(1);
  }, [segment, search, report.period]);
  const totalPages = Math.max(1, Math.ceil(customers.length / pageSize));
  const safePage = Math.min(page, totalPages);
  const startIndex = (safePage - 1) * pageSize;
  const visibleCustomers = customers.slice(startIndex, startIndex + pageSize);
  return (
    <>
      <View style={s.switchRow}>
        {(partial ? ["rfm"] as const : ["rfm", "cohorts"] as const).map((key) => (
          <Pressable
            key={key}
            onPress={() => setView(key)}
            style={[s.switchButton, view === key && s.switchActive]}
          >
            <Text style={[s.switchText, view === key && s.switchTextActive]}>
              {key === "rfm" ? "Müşteri listesi" : "Tekrar gelenler"}
            </Text>
          </Pressable>
        ))}
      </View>
      {view === "rfm" || partial ? (
        <>
          <ScrollView
            horizontal
            showsHorizontalScrollIndicator={false}
            contentContainerStyle={s.filterChips}
          >
            <Pressable
              onPress={() => setSegment("all")}
              style={[s.filterChip, !selectedGroup && s.filterSelected]}
            >
              <Text
                style={[s.chipText, !selectedGroup && { color: "white" }]}
              >
                Tümü
              </Text>
            </Pressable>
            {(partial ? [] : report.segments).map((g) => (
              <Pressable
                key={g.key}
                onPress={() => setSegment(g.key)}
                style={[s.filterChip, selectedGroup?.key === g.key && s.filterSelected]}
              >
                <Text
                  style={[s.chipText, selectedGroup?.key === g.key && { color: "white" }]}
                >
                  {segmentNames[g.key]} · {count(g.count)}
                </Text>
              </Pressable>
            ))}
          </ScrollView>
          {report.storeId && report.summary.anonymousSales && report.summary.anonymousSales.orderCount > 0 && (
            <View style={s.card}>
              <Text style={s.h2}>Misafir (üye olmadan) alışverişler</Text>
              <Text style={s.body}>{count(report.summary.anonymousSales.orderCount)} tamamlanan sipariş · {money(report.summary.anonymousSales.netSales)} net satış</Text>
              <Text style={s.subtle}>Bu siparişler toplam satışına dahildir; üye bilgisi olmadığı için müşteri listesinde ayrı görünmez.</Text>
            </View>
          )}
          <View style={s.search}>
            <Icon name="search-outline" color={C.muted} />
            <TextInput
              style={s.searchInput}
              placeholder="Müşteri no veya ülke ara"
              placeholderTextColor={C.muted}
              value={search}
              onChangeText={setSearch}
              accessibilityLabel="Müşteriler içinde ara"
            />
            {search.length > 0 && (
              <Pressable
                onPress={() => setSearch("")}
                accessibilityRole="button"
                accessibilityLabel="Aramayı temizle"
                style={s.clearBtn}
              >
                <Icon name="close-circle" size={18} color={C.muted} />
              </Pressable>
            )}
          </View>
          <Text style={s.subtle}>
            {customers.length === 0
              ? `Seçili dönemde ${count(totalCustomers)} müşteriden eşleşen bulunamadı.`
              : `${startIndex + 1}–${startIndex + visibleCustomers.length} arası gösteriliyor (toplam ${count(customers.length)} listelenen / ${count(totalCustomers)} müşteri)`}
          </Text>
          <View style={s.card}>
            {visibleCustomers.length === 0 ? (
              <Empty text={totalCustomers > 0 ? "Bu filtreye uygun müşteri bulunamadı." : "Bu dönemde listelenecek müşteri bulunamadı."} />
            ) : (
              visibleCustomers.map((c) => (
                <Pressable
                  key={c.id}
                  style={s.customerRow}
                  onPress={() => onSelect(c)}
                  accessibilityRole="button"
                >
                  <View style={s.avatar}>
                    <Text style={s.avatarText}>{c.id.slice(-2)}</Text>
                  </View>
                  <View style={s.flex}>
                    <Text style={s.productName}>Müşteri #{c.id}</Text>
                    <Text style={s.caption}>
                      {c.frequency} {report.storeId ? "sipariş" : "fatura"} · Son alışveriş: {c.recencyDays} gün önce
                    </Text>
                  </View>
                  <View style={s.alignEnd}>
                    <Text style={s.listValue}>{money(c.netSales, true)}</Text>
                    <Text
                      style={[
                        s.segment,
                        c.segment === "at_risk" && { color: C.amber },
                      ]}
                    >
                      {partial ? "Bu dönemde alışveriş yaptı" : segmentNames[c.segment]}
                    </Text>
                  </View>
                </Pressable>
              ))
            )}
          </View>
          {totalPages > 1 && (
            <View style={s.pagerRow}>
              <Pressable
                disabled={safePage <= 1}
                onPress={() => setPage((prev) => Math.max(1, prev - 1))}
                style={[s.pagerBtn, safePage <= 1 && s.pagerBtnDisabled]}
                accessibilityRole="button"
              >
                <Text style={[s.pagerBtnText, safePage <= 1 && s.pagerBtnTextDisabled]}>
                  ← Önceki
                </Text>
              </Pressable>
              <Text style={s.pagerInfo}>
                Sayfa {safePage} / {totalPages}
              </Text>
              <Pressable
                disabled={safePage >= totalPages}
                onPress={() => setPage((prev) => Math.min(totalPages, prev + 1))}
                style={[s.pagerBtn, safePage >= totalPages && s.pagerBtnDisabled]}
                accessibilityRole="button"
              >
                <Text style={[s.pagerBtnText, safePage >= totalPages && s.pagerBtnTextDisabled]}>
                  Sonraki →
                </Text>
              </Pressable>
            </View>
          )}
          {!partial && <View style={s.note}>
            <Text style={s.noteTitle}>Müşterileri nasıl grupluyoruz?</Text>
            <Text style={s.noteText}>
              Sadık: en az 3 fatura, son alışveriş en fazla 60 gün önce. Yeni:
              tek fatura, en fazla 30 gün önce. Riskte: 90 günden uzun süredir
              alışveriş yok. Gün farkı seçili dönem bitişine göredir.
            </Text>
          </View>}
        </>
      ) : (
        <>
          <View style={s.card}>
            <SectionTitle title="Müşteri geri dönüşü" detail="İlk 6 ay" />
            <Text style={s.subtle}>
              Aynı ay ilk alışverişini yapan müşterilerin sonraki aylarda tekrar
              alışveriş yapma oranı.
            </Text>
            <ScrollView horizontal showsHorizontalScrollIndicator>
              <View>
                <View style={s.heatRow}>
                  <Text style={s.heatLabel}>İlk alışveriş</Text>
                  {Array.from({ length: 6 }, (_, i) => (
                    <Text key={i} style={s.heatHead}>
                      Ay {i}
                    </Text>
                  ))}
                </View>
                {report.cohorts.map((c) => (
                  <View key={c.month} style={s.heatRow}>
                    <View style={s.heatLabel}>
                      <Text style={s.heatMonth}>{monthName(c.month)}</Text>
                      <Text style={s.caption}>{count(c.size)} kişi</Text>
                    </View>
                    {c.cells.map((cell, i) => (
                      <View
                        key={i}
                        style={[
                          s.heatCell,
                          {
                            backgroundColor:
                              cell === null
                                ? "#F1F4F8"
                                : cell.rate > 50
                                  ? "#087F72"
                                  : cell.rate > 20
                                    ? "#9FD9C8"
                                    : cell.rate > 0
                                      ? "#DEF0E9"
                                      : "#F1F4F8",
                          },
                        ]}
                      >
                        <Text
                          style={[
                            s.heatValue,
                            cell && cell.rate > 50 ? { color: "white" } : {},
                          ]}
                        >
                          {cell === null ? "—" : `%${Math.round(cell.rate)}`}
                        </Text>
                      </View>
                    ))}
                  </View>
                ))}
              </View>
            </ScrollView>
            <Text style={s.footnote}>
              — Gözlemlenmedi. %0: dönem gözlemlendi, geri dönüş yok. Son ay
              kısmi olabilir.
            </Text>
          </View>
        </>
      )}
    </>
  );
}

function Source({
  manifest,
  api,
  onConnect,
}: {
  manifest: Manifest;
  api: string;
  onConnect: (url: string) => void;
}) {
  const [draft, setDraft] = useState(api);
  const [validation, setValidation] = useState("");
  const classifications: Record<string, string> = {
    sale: "Satış kalemleri",
    credit: "İptal/kredi notu kalemleri",
    duplicate: "Birebir tekrarlar",
    non_merchandise: "Kargo, ücret ve diğer hareketler",
    non_revenue: "Gelir dışı / eksik açıklama",
    adjustment: "Diğer düzeltmeler",
  };
  return (
    <>
      <View style={s.sourceHero}>
        <View style={s.verifiedIcon}>
          <Icon name="checkmark-circle" color={C.teal} size={34} />
        </View>
        <Text style={s.sourceTitle}>Gerçek kayıtlar. Açık kaynak.</Text>
        <Text style={s.sourceText}>
          Birleşik Krallık’taki bir çevrim içi mağazanın 2010–2011 satış arşivi.
        </Text>
        <Pill>UCI ONLINE RETAIL</Pill>
      </View>
      <View style={s.card}>
        <SectionTitle title="Verinin kapsamı" />
        {[
          ["Kaynak satırı", count(manifest.sourceRows)],
          ["Para birimi", "GBP · İngiliz sterlini"],
          ["Dönem", "01.12.2010 – 09.12.2011"],
          ["Eksik müşteri kodu", count(manifest.missingCustomerRows)],
          ["Birebir tekrar", count(manifest.exactDuplicateRows)],
        ].map(([k, v]) => (
          <View style={s.dataRow} key={k}>
            <Text style={s.body}>{k}</Text>
            <Text style={s.dataValue}>{v}</Text>
          </View>
        ))}
      </View>
      <View style={s.card}>
        <SectionTitle title="Kayıtlar nasıl ele alındı?" />
        {Object.entries(manifest.classifications).map(([k, v]) => (
          <View key={k} style={s.dataRow}>
            <Text style={[s.body, s.flex]}>{classifications[k] ?? k}</Text>
            <Text style={s.dataValue}>{count(v)}</Text>
          </View>
        ))}
        <Text style={s.footnote}>
          Ham kayıtlar korunur. Tekrarlar, ücretler ve gelir dışı hareketler
          satış göstergelerine katılmaz. Müşteri kodu eksik satışlar gelirde
          kalır; müşteri ve geri dönüş analizlerine girmez.
        </Text>
      </View>
      <View style={s.note}>
        <Text style={s.noteTitle}>Bu bir tarihsel veri arşivi</Text>
        <Text style={s.noteText}>
          Veri 9 Aralık 2011’de biter. Aralık 2011 tam ay değildir. Kaynak saat
          dilimi belirtilmediği için tarihleri dönüştürmüyoruz. Satış tutarı kâr
          değildir; maliyet bilgisi yoktur.
        </Text>
      </View>
      <View style={s.card}>
        <SectionTitle title="Bağlantı" />
        <View style={s.connectionState}>
          <View style={[s.dot, { backgroundColor: api ? C.blue : C.teal }]} />
          <Text style={s.body}>
            {api
              ? "Kendi .NET API bağlantın"
              : "Uygulamaya dahil tarihsel veri"}
          </Text>
        </View>
        <Text style={s.subtle}>
          Dahil edilen raporlar gerçek dosyadan hesaplandı; internet olmadan
          açılır. Kendi backend’ine bağlanmak için adresini yaz.
        </Text>
        <TextInput
          value={draft}
          onChangeText={setDraft}
          autoCapitalize="none"
          autoCorrect={false}
          keyboardType="url"
          placeholder="http://192.168.1.10:5156"
          placeholderTextColor={C.muted}
          style={s.apiInput}
          accessibilityLabel="Backend API adresi"
        />
        {validation ? <Text style={s.errorText}>{validation}</Text> : null}
        <Pressable
          style={s.primaryButton}
          onPress={() => {
            try {
              onConnect(normalizeApiUrl(draft));
              setValidation("");
            } catch (e) {
              setValidation((e as Error).message);
            }
          }}
        >
          <Text style={s.primaryButtonText}>API’ye bağlan</Text>
          <Icon name="arrow-forward" color="white" size={18} />
        </Pressable>
        {api ? (
          <Pressable
            onPress={() => {
              onConnect("");
              setDraft("");
            }}
            style={s.secondaryButton}
          >
            <Text style={s.textLink}>Dahil edilen veriye dön</Text>
          </Pressable>
        ) : null}
      </View>
      <Pressable
        style={s.card}
        onPress={() => Linking.openURL(manifest.sourceUrl)}
        accessibilityRole="link"
      >
        <View style={s.rowBetween}>
          <View style={s.flex}>
            <Text style={s.h2}>Kaynağı incele</Text>
            <Text style={s.subtle}>Chen, D. (2015) · UCI · CC BY 4.0</Text>
          </View>
          <Icon name="open-outline" color={C.teal} />
        </View>
      </Pressable>
    </>
  );
}

function Main() {
  const money = useMoney();
  const [workspace, setWorkspace] = useState(false);
  const [connectionReturnId, setConnectionReturnId] = useState<string | null>(
    null,
  );
  const [accountLink, setAccountLink] = useState<{
    action: AccountLink;
    apiBase: string;
  } | null>(null);
  const [linkError, setLinkError] = useState("");
  function openAccountLink(value: string, configuredApi?: string) {
    const action = parseAccountLink(value, accountWebOrigin());
    const apiBase =
      configuredApi ??
      process.env.EXPO_PUBLIC_STORE_API_URL ??
      (Platform.OS === "web" && __DEV__ ? "http://localhost:5156" : "");
    if (!apiBase)
      throw new Error(
        "Hesap bağlantısı için uygulamanın sunucu adresi yapılandırılmalıdır.",
      );
    setLinkError("");
    setWorkspace(false);
    setConnectionReturnId(null);
    setAccountLink({ action, apiBase });
  }
  useEffect(() => {
    function receive(value: string | null) {
      if (
        !value ||
        (!value.includes("#account/") && !value.includes("#store-connection/"))
      )
        return;
      try {
        const storeId = storeConnectionReturn(value, accountWebOrigin());
        if (storeId) {
          setConnectionReturnId(storeId);
          setAccountLink(null);
          setWorkspace(true);
        } else openAccountLink(value);
      } catch (e) {
        setLinkError((e as Error).message);
      }
      if (Platform.OS === "web")
        window.history.replaceState(
          null,
          "",
          window.location.pathname + window.location.search,
        );
    }
    if (Platform.OS === "web") {
      receive(window.location.href);
      const listener = () => receive(window.location.href);
      window.addEventListener("hashchange", listener);
      return () => window.removeEventListener("hashchange", listener);
    }
    let active = true;
    Linking.getInitialURL()
      .then((value) => {
        if (active) receive(value ?? null);
      })
      .catch(() => {
        if (active) setLinkError("Hesap bağlantısı açılamadı.");
      });
    const subscription = Linking.addEventListener("url", (e) => receive(e.url));
    return () => {
      active = false;
      subscription.remove();
    };
  }, []);
  const [tab, setTab] = useState<Tab>("overview");
  const [period, setPeriod] = useState("all");
  const [api, setApi] = useState(process.env.EXPO_PUBLIC_RETAIL_API_URL ?? "");
  const [manifest, setManifest] = useState(bundled.metadata);
  const [report, setReport] = useState(bundled.reports.all);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");
  const [refresh, setRefresh] = useState(0);
  const [periodModal, setPeriodModal] = useState(false);
  const [detail, setDetail] = useState<Product | Customer | null>(null);
  const [legalPage, setLegalPage] = useState<LegalPageKey | null>(() =>
    Platform.OS === "web" ? parseLegalHash(window.location.hash) : null,
  );
  function openLegal(page: LegalPageKey) {
    setLegalPage(page);
    if (Platform.OS === "web") {
      window.history.replaceState(
        null,
        "",
        `${window.location.pathname}${window.location.search}#${page}`,
      );
    }
  }
  function closeLegal() {
    setLegalPage(null);
    if (Platform.OS === "web" && parseLegalHash(window.location.hash)) {
      window.history.replaceState(
        null,
        "",
        window.location.pathname + window.location.search,
      );
    }
  }
  useEffect(() => {
    if (Platform.OS !== "web") return;
    const onHash = () => {
      const parsed = parseLegalHash(window.location.hash);
      if (parsed) setLegalPage(parsed);
    };
    window.addEventListener("hashchange", onHash);
    return () => window.removeEventListener("hashchange", onHash);
  }, []);
  useEffect(() => {
    if (!api) {
      setManifest(bundled.metadata);
      setReport(bundled.reports[period]);
      setError("");
      setLoading(false);
      return;
    }
    let active = true;
    const controller = new AbortController();
    const timer = setTimeout(() => {
      controller.abort();
      if (active) {
        setError(
          "Bağlantı zaman aşımına uğradı. API adresini ve aynı Wi-Fi ağında olduğunu kontrol et.",
        );
        setLoading(false);
      }
    }, 10000);
    setLoading(true);
    setError("");
    Promise.resolve()
      .then(() => loadRemote(normalizeApiUrl(api), period, controller.signal))
      .then((result) => {
        if (active && !controller.signal.aborted) {
          setManifest(result.manifest);
          setReport(result.report);
        }
      })
      .catch((e) => {
        if (active && !controller.signal.aborted)
          setError((e as Error).message);
      })
      .finally(() => {
        clearTimeout(timer);
        if (active) setLoading(false);
      });
    return () => {
      active = false;
      clearTimeout(timer);
      controller.abort();
    };
  }, [api, period, refresh]);
  const title = {
    overview: "Satış özeti",
    products: "Ürün performansı",
    customers: "Müşteriyi anla",
    source: "Verinin hikâyesi",
  }[tab];
  const periods = Object.keys(bundled.reports).sort((a, b) =>
    a === "all" ? -1 : b === "all" ? 1 : b.localeCompare(a),
  );
  const product = detail && "sku" in detail ? detail : null;
  const customer = detail && "id" in detail ? detail : null;
  return (
    <SafeAreaView style={s.safe} edges={["top", "bottom"]}>
      <StatusBar style="dark" />
      <View style={s.app}>
        <View style={s.header}>
          <View style={s.brand}>
            <View style={s.logo}>
              <Icon name="analytics" color="white" size={22} />
            </View>
            <View>
              <Text style={s.brandName}>Commerce</Text>
              <Text style={s.brandSub}>ANALYTICS</Text>
            </View>
          </View>
          <Pressable
            accessibilityRole="button"
            onPress={() => setWorkspace(true)}
            accessibilityLabel="Kendi mağazamı aç"
          >
            <Pill>MAĞAZAM →</Pill>
          </Pressable>
        </View>
        {accountLink && (
          <Modal
            animationType="slide"
            onRequestClose={() => setAccountLink(null)}
          >
            <AccountLinkScreen
              action={accountLink.action}
              apiBase={accountLink.apiBase}
              onClose={() => {
                setAccountLink(null);
                setWorkspace(true);
              }}
            />
          </Modal>
        )}
        {linkError ? (
          <View style={s.card}>
            <Text style={s.errorText}>{linkError}</Text>
          </View>
        ) : null}
        {workspace && (
          <Modal
            animationType="slide"
            onRequestClose={() => {
              setWorkspace(false);
              setConnectionReturnId(null);
            }}
          >
            <StoreWorkspace
              onClose={() => {
                setWorkspace(false);
                setConnectionReturnId(null);
              }}
              initialStoreId={connectionReturnId}
              onOpenAccountLink={openAccountLink}
              renderReport={(r) => (
                <CurrencyContext.Provider value={r.currency}>
                  <PrivateAnalytics
                    key={`${r.storeId}:${r.snapshotVersion}:${r.period}`}
                    report={r}
                  />
                </CurrencyContext.Provider>
              )}
            />
          </Modal>
        )}
        <ScrollView
          key={tab}
          style={s.scroll}
          contentContainerStyle={s.content}
          showsVerticalScrollIndicator={false}
          refreshControl={
            <RefreshControl
              refreshing={loading && !error}
              onRefresh={() => setRefresh((r) => r + 1)}
              tintColor={C.teal}
            />
          }
        >
          <Text style={s.eyebrow}>ÖRNEK MAĞAZA · TARİHSEL VERİ</Text>
          <Text style={s.title}>{title}</Text>
          <Text style={s.subtitle}>
            {tab === "source"
              ? "Kaynak, hesaplama kuralları ve bağlantı."
              : "Satışlarını, ürünlerini ve müşterilerini keşfet."}
          </Text>
          {tab !== "source" && (() => {
            const currentIdx = periods.indexOf(period);
            const hasPrev = currentIdx >= 0 && currentIdx < periods.length - 1;
            const hasNext = currentIdx > 0;
            return (
              <View style={s.periodBar}>
                <Pressable
                  disabled={!hasPrev}
                  onPress={() => hasPrev && setPeriod(periods[currentIdx + 1])}
                  style={[s.periodArrowBtn, !hasPrev && s.periodArrowDisabled]}
                  accessibilityRole="button"
                  accessibilityLabel="Önceki dönem"
                >
                  <Icon name="chevron-back" size={18} color={hasPrev ? C.ink : "#C5D0DF"} />
                </Pressable>
                <Pressable
                  onPress={() => setPeriodModal(true)}
                  style={s.periodCenterBtn}
                  accessibilityRole="button"
                  accessibilityLabel="Rapor dönemini değiştir"
                >
                  <View style={s.periodIcon}>
                    <Icon name="calendar-outline" color={C.teal} size={18} />
                  </View>
                  <View style={s.flex}>
                    <Text style={s.periodLabel}>
                      {period === "all" ? "Tüm dönem" : monthName(period)}
                    </Text>
                    <Text style={s.caption}>
                      {period === "all"
                        ? "Aralık 2010 – Aralık 2011"
                        : period === "2011-12"
                          ? "1–9 Aralık · kısmi ay"
                          : "Aylık satış raporu"}
                    </Text>
                  </View>
                  <Icon name="chevron-down" color={C.muted} size={17} />
                </Pressable>
                <Pressable
                  disabled={!hasNext}
                  onPress={() => hasNext && setPeriod(periods[currentIdx - 1])}
                  style={[s.periodArrowBtn, !hasNext && s.periodArrowDisabled]}
                  accessibilityRole="button"
                  accessibilityLabel="Sonraki dönem"
                >
                  <Icon name="chevron-forward" size={18} color={hasNext ? C.ink : "#C5D0DF"} />
                </Pressable>
              </View>
            );
          })()}
          {error && tab !== "source" ? (
            <View style={s.card}>
              <Icon name="cloud-offline-outline" color={C.amber} size={30} />
              <Text style={s.h2}>Veriye ulaşılamadı</Text>
              <Text style={s.body}>{error}</Text>
              <Pressable
                style={s.primaryButton}
                onPress={() => setRefresh((r) => r + 1)}
              >
                <Text style={s.primaryButtonText}>Tekrar dene</Text>
              </Pressable>
              <Pressable
                style={s.secondaryButton}
                onPress={() => setTab("source")}
              >
                <Text style={s.textLink}>Bağlantı ayarlarını aç</Text>
              </Pressable>
            </View>
          ) : loading && tab !== "source" ? (
            <View style={s.empty}>
              <ActivityIndicator size="large" color={C.teal} />
              <Text style={s.body}>Rapor alınıyor…</Text>
            </View>
          ) : (
            <>
              {tab === "overview" && (() => {
                const idx = periods.indexOf(period);
                const prevKey =
                  !api && period !== "all" && idx >= 0 && idx < periods.length - 1
                    ? periods[idx + 1]
                    : null;
                const prevReport =
                  prevKey && prevKey !== "all" ? bundled.reports[prevKey] : null;
                return (
                  <Overview
                    report={report}
                    previousReport={prevReport}
                    onProducts={() => setTab("products")}
                  />
                );
              })()}
              {tab === "products" && (
                <ProductList report={report} onSelect={setDetail} />
              )}
              {tab === "customers" && (
                <Customers report={report} onSelect={setDetail} />
              )}
              {tab === "source" && (
                <Source
                  manifest={manifest}
                  api={api}
                  onConnect={(url) => {
                    setApi(url);
                    setError("");
                  }}
                />
              )}
            </>
          )}
          <Text style={s.footer}>UCI Online Retail · 2010–2011 · GBP</Text>
          <View style={s.legalLinks}>
            {(
              [
                ["pricing", "Fiyatlandırma"],
                ["privacy", "Gizlilik"],
                ["terms", "Koşullar"],
                ["refund", "İade"],
              ] as [LegalPageKey, string][]
            ).map(([key, label]) => (
              <Pressable
                key={key}
                accessibilityRole="link"
                onPress={() => openLegal(key)}
                style={s.legalLinkBtn}
              >
                <Text style={s.legalLinkText}>{label}</Text>
              </Pressable>
            ))}
          </View>
        </ScrollView>
        <View style={s.bottomNav}>
          {tabs.map((t) => (
            <Pressable
              key={t.key}
              onPress={() => setTab(t.key)}
              style={s.navItem}
              accessibilityRole="tab"
              accessibilityState={{ selected: tab === t.key }}
              accessibilityLabel={t.label}
            >
              <View style={[s.navIcon, tab === t.key && s.navIconActive]}>
                <Icon
                  name={t.icon}
                  size={22}
                  color={tab === t.key ? C.teal : "#8C9AAE"}
                />
              </View>
              <Text
                style={[
                  s.navLabel,
                  tab === t.key && { color: C.teal, fontWeight: "700" },
                ]}
              >
                {t.label}
              </Text>
            </Pressable>
          ))}
        </View>
        <Modal
          transparent
          visible={periodModal}
          animationType="slide"
          onRequestClose={() => setPeriodModal(false)}
        >
          <View style={s.backdrop}>
            <Pressable
              style={s.backdropTouch}
              onPress={() => setPeriodModal(false)}
              accessibilityLabel="Dönem seçiciyi kapat"
            />
            <View style={s.sheet}>
              <View style={s.sheetHandle} />
              <View style={s.rowBetween}>
                <Text style={s.h2}>Dönem seç</Text>
                <Pressable
                  onPress={() => setPeriodModal(false)}
                  accessibilityLabel="Kapat"
                >
                  <Icon name="close" />
                </Pressable>
              </View>
              <Text style={s.subtle}>Ay seçerek veya tüm döneme geçerek raporu filtrele</Text>
              <Pressable
                style={[s.periodAllCard, period === "all" && s.periodAllCardActive]}
                onPress={() => {
                  setPeriod("all");
                  setPeriodModal(false);
                }}
              >
                <View style={s.flex}>
                  <Text style={[s.periodAllTitle, period === "all" && { color: C.teal }]}>
                    Tüm dönem
                  </Text>
                  <Text style={s.caption}>Aralık 2010 – Aralık 2011 · genel toplam</Text>
                </View>
                {period === "all" && (
                  <Icon name="checkmark-circle" color={C.teal} size={22} />
                )}
              </Pressable>
              <ScrollView style={{ maxHeight: 360 }} showsVerticalScrollIndicator={false}>
                {Array.from(
                  periods
                    .filter((p) => p !== "all")
                    .reduce((map, p) => {
                      const year = p.slice(0, 4);
                      const list = map.get(year) ?? [];
                      list.push(p);
                      map.set(year, list);
                      return map;
                    }, new Map<string, string[]>()),
                ).map(([year, yearPeriods]) => (
                  <View key={year} style={s.yearGroup}>
                    <Text style={s.yearLabel}>{year}</Text>
                    <View style={s.monthGrid}>
                      {yearPeriods.map((p) => {
                        const active = period === p;
                        const label = monthName(p).replace(` ${year}`, "");
                        return (
                          <Pressable
                            key={p}
                            style={[s.monthTile, active && s.monthTileActive]}
                            onPress={() => {
                              setPeriod(p);
                              setPeriodModal(false);
                            }}
                          >
                            <Text style={[s.monthTileText, active && s.monthTileTextActive]}>
                              {label}
                            </Text>
                            {p === "2011-12" && (
                              <Text style={[s.monthTileSub, active && { color: "#D4F5EA" }]}>
                                kısmi
                              </Text>
                            )}
                          </Pressable>
                        );
                      })}
                    </View>
                  </View>
                ))}
              </ScrollView>
            </View>
          </View>
        </Modal>
        <Modal
          transparent
          visible={!!detail}
          animationType="slide"
          onRequestClose={() => setDetail(null)}
        >
          <View style={s.backdrop}>
            <Pressable
              style={s.backdropTouch}
              onPress={() => setDetail(null)}
              accessibilityLabel="Ayrıntıyı kapat"
            />
            <View style={s.sheet}>
              <View style={s.sheetHandle} />
              <View style={s.rowBetween}>
                <Pill>{product ? "ÜRÜN DETAYI" : "MÜŞTERİ DETAYI"}</Pill>
                <Pressable
                  onPress={() => setDetail(null)}
                  accessibilityLabel="Kapat"
                >
                  <Icon name="close" />
                </Pressable>
              </View>
              <Text style={s.detailTitle}>
                {product?.name ?? `Müşteri #${customer?.id}`}
              </Text>
              <Text style={s.subtle}>{product?.sku ?? customer?.country}</Text>
              <Text style={s.detailValue}>{money(detail?.netSales ?? 0)}</Text>
              <Text style={s.caption}>Seçili dönemde net ürün satışı</Text>
              {product && (
                <>
                  <View style={s.dataRow}>
                    <Text style={s.body}>Satılan adet</Text>
                    <Text style={s.dataValue}>{count(product.unitsSold)}</Text>
                  </View>
                  <View style={s.dataRow}>
                    <Text style={s.body}>İptal/kredi notu adedi</Text>
                    <Text style={s.dataValue}>
                      {product.creditedUnits == null
                        ? "Bilgi yok"
                        : count(product.creditedUnits)}
                    </Text>
                  </View>
                </>
              )}
              {customer && (
                <>
                  <View style={s.dataRow}>
                    <Text style={s.body}>Satış faturası</Text>
                    <Text style={s.dataValue}>{customer.frequency}</Text>
                  </View>
                  <View style={s.dataRow}>
                    <Text style={s.body}>Son alışverişten geçen gün</Text>
                    <Text style={s.dataValue}>{customer.recencyDays}</Text>
                  </View>
                  <View style={s.dataRow}>
                    <Text style={s.body}>Grup</Text>
                    <Text style={s.dataValue}>
                      {report.source ? "Bu dönemde alışveriş yaptı" : segmentNames[customer.segment]}
                    </Text>
                  </View>
                </>
              )}
              <Pressable
                style={s.primaryButton}
                onPress={() => setDetail(null)}
              >
                <Text style={s.primaryButtonText}>Tamam</Text>
              </Pressable>
            </View>
          </View>
        </Modal>
        <LegalModal
          page={legalPage}
          onClose={closeLegal}
          onStartFree={() => {
            closeLegal();
            setWorkspace(true);
          }}
        />
      </View>
    </SafeAreaView>
  );
}

function PrivateAnalytics({ report }: { report: Report }) {
  const money = useMoney();
  const [view, setView] = useState("overview");
  const [selected, setSelected] = useState<Product | Customer | null>(null);
  if (selected)
    return (
      <View style={s.card}>
        <Pressable onPress={() => setSelected(null)}>
          <Text style={s.textLink}>← Listeye dön</Text>
        </Pressable>
        <Text style={s.h2}>
          {"sku" in selected ? selected.name : `Müşteri ${selected.id}`}
        </Text>
        <Text style={s.detailValue}>{money(selected.netSales)}</Text>
        <Text style={s.body}>
          {"sku" in selected
            ? `${selected.sku} · ${count(selected.unitsSold)} adet`
            : `${selected.frequency} sipariş · Dönem sonuna göre ${selected.recencyDays} gün`}
        </Text>
        {"sku" in selected && (
          <Text style={s.footnote}>
            Bu raporda iade adedi gösterilmez. İade tutarı net satıştan düşülmüştür.
          </Text>
        )}
      </View>
    );
  return (
    <>
      <View style={s.switchRow}>
        {[
          ["overview", "Genel bakış"],
          ["products", "Ürünler"],
          ["customers", "Müşteriler"],
        ].map(([key, label]) => (
          <Pressable
            key={key}
            onPress={() => setView(key)}
            style={[s.switchButton, view === key && s.switchActive]}
          >
            <Text style={[s.switchText, view === key && s.switchTextActive]}>
              {label}
            </Text>
          </Pressable>
        ))}
      </View>
      {view === "overview" && (
        <Overview report={report} onProducts={() => setView("products")} />
      )}
      {view === "products" && (
        <ProductList report={report} onSelect={setSelected} />
      )}
      {view === "customers" && (
        <Customers report={report} onSelect={setSelected} />
      )}
    </>
  );
}

export default function App() {
  return (
    <SafeAreaProvider>
      <Main />
    </SafeAreaProvider>
  );
}

const s = StyleSheet.create({
  safe: { flex: 1, backgroundColor: C.bg },
  app: {
    flex: 1,
    width: "100%",
    maxWidth: 480,
    alignSelf: "center",
    backgroundColor: C.bg,
  },
  flex: { flex: 1 },
  alignEnd: { alignItems: "flex-end" },
  header: {
    flexDirection: "row",
    alignItems: "center",
    justifyContent: "space-between",
    paddingHorizontal: 24,
    paddingTop: 14,
    paddingBottom: 18,
  },
  brand: { flexDirection: "row", gap: 10, alignItems: "center" },
  logo: {
    width: 38,
    height: 38,
    backgroundColor: C.teal,
    borderRadius: 13,
    justifyContent: "center",
    alignItems: "center",
  },
  brandName: {
    fontSize: 17,
    fontWeight: "800",
    color: C.ink,
    letterSpacing: -0.4,
  },
  brandSub: {
    fontSize: 8,
    color: C.muted,
    fontWeight: "700",
    letterSpacing: 2.1,
    marginTop: 1,
  },
  pill: {
    backgroundColor: C.mint,
    paddingHorizontal: 10,
    paddingVertical: 7,
    borderRadius: 8,
    alignSelf: "flex-start",
  },
  pillText: {
    fontSize: 9,
    letterSpacing: 0.9,
    fontWeight: "800",
    color: C.teal,
  },
  scroll: { flex: 1 },
  content: { paddingHorizontal: 22, paddingTop: 8, paddingBottom: 20, gap: 16 },
  eyebrow: {
    fontSize: 9,
    letterSpacing: 2,
    fontWeight: "700",
    color: C.teal,
    marginTop: 4,
  },
  title: {
    fontSize: 31,
    fontWeight: "800",
    color: C.ink,
    letterSpacing: -0.9,
    marginTop: -6,
  },
  subtitle: { fontSize: 12, color: C.muted, lineHeight: 19, marginTop: -10 },
  periodPicker: {
    flexDirection: "row",
    alignItems: "center",
    backgroundColor: C.white,
    borderWidth: 1,
    borderColor: C.line,
    borderRadius: 15,
    padding: 12,
    gap: 11,
    marginTop: 2,
  },
  periodIcon: { padding: 10, backgroundColor: "#EDF7F3", borderRadius: 10 },
  periodLabel: {
    color: C.ink,
    fontWeight: "700",
    fontSize: 13,
    marginBottom: 3,
  },
  caption: { color: C.muted, fontSize: 10, lineHeight: 16 },
  hero: { borderRadius: 23, padding: 23, gap: 9 },
  rowBetween: {
    flexDirection: "row",
    alignItems: "center",
    justifyContent: "space-between",
    gap: 10,
  },
  heroCaption: {
    color: "#95B8BF",
    fontSize: 10,
    letterSpacing: 1.6,
    fontWeight: "700",
  },
  heroIcon: {
    width: 34,
    height: 34,
    borderRadius: 12,
    backgroundColor: "#FFFFFF0E",
    alignItems: "center",
    justifyContent: "center",
  },
  heroValue: {
    color: "#FFF",
    fontSize: 37,
    letterSpacing: -1.3,
    fontWeight: "700",
    marginTop: -3,
  },
  heroSub: { color: "#9CBEBC", fontSize: 10 },
  heroDivider: { height: 1, backgroundColor: "#FFFFFF18", marginVertical: 8 },
  heroSmall: { color: "#9EBFBC", fontSize: 9 },
  heroDetail: {
    color: "#ECFAF6",
    fontSize: 15,
    fontWeight: "700",
    marginTop: 5,
  },
  kpiGrid: { flexDirection: "row", flexWrap: "wrap", gap: 12 },
  kpi: {
    width: "48%",
    flexGrow: 1,
    backgroundColor: "white",
    borderRadius: 17,
    padding: 16,
    borderWidth: 1,
    borderColor: C.line,
    gap: 8,
  },
  kpiIcon: {
    width: 33,
    height: 33,
    borderRadius: 11,
    alignItems: "center",
    justifyContent: "center",
  },
  kpiValue: {
    color: C.ink,
    fontSize: 23,
    fontWeight: "700",
    letterSpacing: -0.7,
    marginTop: 2,
  },
  card: {
    backgroundColor: "white",
    borderRadius: 19,
    padding: 19,
    borderWidth: 1,
    borderColor: C.line,
    gap: 10,
  },
  sectionTitle: {
    flexDirection: "row",
    alignItems: "center",
    justifyContent: "space-between",
    marginBottom: 4,
    gap: 8,
  },
  h2: { color: C.ink, fontSize: 15, fontWeight: "700", letterSpacing: -0.25 },
  body: { fontSize: 12, color: "#53647B", lineHeight: 20 },
  subtle: { fontSize: 11, color: C.muted, lineHeight: 18 },
  chartTop: {
    flexDirection: "row",
    justifyContent: "space-between",
    alignItems: "center",
    marginBottom: 4,
  },
  chartValue: {
    fontSize: 22,
    color: C.ink,
    fontWeight: "700",
    marginTop: 3,
    letterSpacing: -0.6,
  },
  legend: { flexDirection: "row", alignItems: "center", gap: 5 },
  dot: { width: 6, height: 6, borderRadius: 3, backgroundColor: C.teal },
  chartAxis: {
    flexDirection: "row",
    justifyContent: "space-between",
    marginTop: -4,
  },
  footnote: { fontSize: 10, color: C.muted, lineHeight: 17, marginTop: 5 },
  insight: {
    flexDirection: "row",
    gap: 12,
    padding: 16,
    borderRadius: 15,
    backgroundColor: "#E7F3ED",
  },
  insightIcon: { marginTop: 1 },
  insightTitle: {
    fontSize: 12,
    color: "#24675B",
    fontWeight: "700",
    marginBottom: 4,
  },
  insightText: { fontSize: 11, color: "#4A766B", lineHeight: 18 },
  miniProduct: {
    flexDirection: "row",
    gap: 10,
    alignItems: "center",
    borderTopWidth: 1,
    borderTopColor: "#F0F3F8",
    paddingTop: 12,
    marginTop: 1,
  },
  productIcon: {
    width: 38,
    height: 38,
    borderRadius: 12,
    justifyContent: "center",
    alignItems: "center",
  },
  productName: {
    fontSize: 11,
    color: C.ink,
    fontWeight: "600",
    lineHeight: 17,
    marginBottom: 3,
  },
  listValue: { color: C.ink, fontSize: 12, fontWeight: "700" },
  textLink: { color: C.teal, fontSize: 11, fontWeight: "700" },
  countryRow: { gap: 7, marginBottom: 5 },
  barTrack: { height: 5, borderRadius: 5, backgroundColor: "#F1F5F6" },
  barFill: { height: 5, borderRadius: 5 },
  search: {
    flexDirection: "row",
    alignItems: "center",
    gap: 10,
    paddingHorizontal: 14,
    height: 48,
    borderRadius: 13,
    borderWidth: 1,
    borderColor: C.line,
    backgroundColor: "white",
  },
  searchInput: {
    flex: 1,
    color: C.ink,
    fontSize: 12,
    height: "100%",
    outlineWidth: 0,
  },
  switchRow: {
    flexDirection: "row",
    backgroundColor: "#E8EDF4",
    padding: 4,
    borderRadius: 12,
    gap: 3,
  },
  switchButton: {
    flex: 1,
    paddingVertical: 10,
    alignItems: "center",
    borderRadius: 9,
  },
  switchActive: { backgroundColor: "white" },
  switchText: { fontSize: 11, color: C.muted, fontWeight: "600" },
  switchTextActive: { color: C.ink, fontWeight: "700" },
  productRow: {
    flexDirection: "row",
    gap: 10,
    paddingVertical: 14,
    borderBottomWidth: 1,
    borderBottomColor: "#F0F3F8",
    alignItems: "center",
  },
  rank: { color: "#ABB7C6", fontSize: 11, fontWeight: "700", width: 20 },
  filterChips: { gap: 7, paddingVertical: 2 },
  filterChip: {
    borderRadius: 18,
    paddingHorizontal: 13,
    paddingVertical: 9,
    borderWidth: 1,
    borderColor: C.line,
    backgroundColor: "white",
  },
  filterSelected: { backgroundColor: C.teal, borderColor: C.teal },
  chipText: { fontSize: 11, color: C.muted, fontWeight: "600" },
  customerRow: {
    flexDirection: "row",
    gap: 11,
    alignItems: "center",
    paddingVertical: 13,
    borderBottomWidth: 1,
    borderBottomColor: "#F0F3F8",
  },
  avatar: {
    width: 36,
    height: 36,
    borderRadius: 13,
    backgroundColor: "#EBF2F7",
    alignItems: "center",
    justifyContent: "center",
  },
  avatarText: { fontSize: 12, color: "#55748D", fontWeight: "700" },
  segment: { fontSize: 9, color: C.teal, marginTop: 4, fontWeight: "600" },
  note: { backgroundColor: "#EDF1F7", padding: 17, borderRadius: 15, gap: 7 },
  noteTitle: { color: "#425874", fontSize: 12, fontWeight: "700" },
  noteText: { color: "#718198", fontSize: 11, lineHeight: 19 },
  heatRow: {
    flexDirection: "row",
    gap: 5,
    marginVertical: 3,
    alignItems: "center",
  },
  heatLabel: { width: 112 },
  heatMonth: { fontSize: 10, color: C.ink, fontWeight: "600", marginBottom: 3 },
  heatHead: { width: 48, textAlign: "center", color: C.muted, fontSize: 10 },
  heatCell: {
    width: 48,
    height: 43,
    borderRadius: 7,
    alignItems: "center",
    justifyContent: "center",
  },
  heatValue: { fontSize: 11, color: "#267264", fontWeight: "700" },
  sourceHero: {
    alignItems: "center",
    paddingVertical: 20,
    paddingHorizontal: 8,
    gap: 12,
  },
  verifiedIcon: {
    width: 66,
    height: 66,
    borderRadius: 24,
    backgroundColor: C.mint,
    alignItems: "center",
    justifyContent: "center",
  },
  sourceTitle: {
    fontSize: 21,
    fontWeight: "700",
    color: C.ink,
    letterSpacing: -0.6,
    textAlign: "center",
  },
  sourceText: {
    fontSize: 12,
    color: C.muted,
    lineHeight: 20,
    textAlign: "center",
    maxWidth: 280,
  },
  dataRow: {
    flexDirection: "row",
    gap: 12,
    alignItems: "center",
    justifyContent: "space-between",
    paddingVertical: 9,
    borderBottomWidth: 1,
    borderBottomColor: "#F1F4F8",
  },
  dataValue: {
    color: C.ink,
    fontSize: 11,
    fontWeight: "600",
    textAlign: "right",
  },
  connectionState: { flexDirection: "row", gap: 8, alignItems: "center" },
  apiInput: {
    backgroundColor: C.bg,
    borderWidth: 1,
    borderColor: C.line,
    borderRadius: 10,
    height: 44,
    paddingHorizontal: 12,
    fontSize: 12,
    color: C.ink,
    marginTop: 6,
  },
  errorText: { fontSize: 11, color: "#B45637", lineHeight: 18 },
  primaryButton: {
    flexDirection: "row",
    alignItems: "center",
    justifyContent: "center",
    gap: 9,
    borderRadius: 12,
    backgroundColor: C.teal,
    padding: 14,
    marginTop: 9,
  },
  primaryButtonText: { color: "white", fontSize: 12, fontWeight: "700" },
  secondaryButton: { alignItems: "center", padding: 10, marginTop: 3 },
  empty: { paddingVertical: 35, gap: 12, alignItems: "center" },
  footer: {
    textAlign: "center",
    fontSize: 9,
    color: "#96A4B6",
    marginTop: 7,
    marginBottom: 10,
  },
  bottomNav: {
    backgroundColor: "white",
    borderTopWidth: 1,
    borderTopColor: C.line,
    flexDirection: "row",
    paddingVertical: 8,
    paddingHorizontal: 10,
  },
  navItem: { flex: 1, alignItems: "center", paddingVertical: 2, gap: 4 },
  navIcon: {
    width: 42,
    height: 31,
    alignItems: "center",
    justifyContent: "center",
    borderRadius: 10,
  },
  navIconActive: { backgroundColor: "#E5F4EE" },
  navLabel: { fontSize: 9, color: "#8C9AAE" },
  backdrop: {
    flex: 1,
    backgroundColor: "#0E1C37AA",
    justifyContent: "flex-end",
    alignItems: "center",
  },
  backdropTouch: { position: "absolute", top: 0, right: 0, bottom: 0, left: 0 },
  sheet: {
    width: "100%",
    maxWidth: 480,
    backgroundColor: "white",
    padding: 25,
    paddingBottom: 36,
    borderTopLeftRadius: 27,
    borderTopRightRadius: 27,
    gap: 12,
  },
  sheetHandle: {
    width: 35,
    height: 4,
    borderRadius: 2,
    backgroundColor: "#DDE3EC",
    alignSelf: "center",
    marginTop: -12,
    marginBottom: 8,
  },
  periodOption: {
    paddingVertical: 15,
    borderBottomWidth: 1,
    borderBottomColor: C.line,
    flexDirection: "row",
    alignItems: "center",
    justifyContent: "space-between",
  },
  detailTitle: {
    color: C.ink,
    fontSize: 22,
    fontWeight: "700",
    lineHeight: 30,
    marginTop: 8,
  },
  detailValue: {
    color: C.teal,
    fontSize: 33,
    fontWeight: "700",
    marginTop: 10,
    letterSpacing: -0.8,
  },
  legalLinks: {
    flexDirection: "row",
    flexWrap: "wrap",
    justifyContent: "center",
    gap: 14,
    marginTop: 4,
    marginBottom: 8,
  },
  legalLinkBtn: {
    paddingVertical: 4,
    paddingHorizontal: 2,
  },
  legalLinkText: {
    color: C.muted,
    fontSize: 12,
    fontWeight: "600",
  },
  quickSummaryCard: {
    backgroundColor: C.white,
    borderRadius: 18,
    borderWidth: 1,
    borderColor: C.line,
    paddingVertical: 14,
    paddingHorizontal: 16,
    flexDirection: "row",
    alignItems: "center",
    gap: 14,
  },
  quickSummaryItem: {
    flex: 1,
    gap: 3,
  },
  quickSummaryStat: {
    alignItems: "flex-end",
    gap: 2,
    minWidth: 82,
  },
  quickSummaryDivider: {
    width: 1,
    height: 44,
    backgroundColor: C.line,
  },
  quickSummaryLabel: {
    color: C.teal,
    fontSize: 10,
    fontWeight: "800",
    letterSpacing: 0.7,
  },
  quickSummaryTitle: {
    color: C.ink,
    fontSize: 14,
    fontWeight: "700",
  },
  quickSummaryBig: {
    color: C.ink,
    fontSize: 20,
    fontWeight: "800",
  },
  clearBtn: {
    padding: 4,
  },
  rankBadge: {
    width: 30,
    height: 30,
    borderRadius: 10,
    backgroundColor: "#F1F5FA",
    alignItems: "center",
    justifyContent: "center",
  },
  rankBadgeTop: {
    backgroundColor: C.mint,
  },
  rankBadgeText: {
    color: C.muted,
    fontSize: 12,
    fontWeight: "800",
  },
  rankBadgeTextTop: {
    color: C.teal,
  },
  pagerRow: {
    flexDirection: "row",
    alignItems: "center",
    justifyContent: "space-between",
    backgroundColor: C.white,
    borderRadius: 16,
    borderWidth: 1,
    borderColor: C.line,
    paddingVertical: 10,
    paddingHorizontal: 14,
  },
  pagerBtn: {
    paddingVertical: 7,
    paddingHorizontal: 12,
    borderRadius: 10,
    backgroundColor: C.mint,
  },
  pagerBtnDisabled: {
    backgroundColor: "#F1F5FA",
  },
  pagerBtnText: {
    color: C.teal,
    fontSize: 13,
    fontWeight: "700",
  },
  pagerBtnTextDisabled: {
    color: "#B4C0D0",
  },
  pagerInfo: {
    color: C.ink,
    fontSize: 13,
    fontWeight: "700",
  },
  periodBar: {
    backgroundColor: C.white,
    borderRadius: 18,
    borderWidth: 1,
    borderColor: C.line,
    flexDirection: "row",
    alignItems: "center",
    padding: 6,
    gap: 4,
  },
  periodArrowBtn: {
    width: 38,
    height: 44,
    borderRadius: 12,
    alignItems: "center",
    justifyContent: "center",
    backgroundColor: "#F5F8FC",
  },
  periodArrowDisabled: {
    backgroundColor: "transparent",
  },
  periodCenterBtn: {
    flex: 1,
    flexDirection: "row",
    alignItems: "center",
    gap: 12,
    paddingVertical: 4,
    paddingHorizontal: 6,
  },
  periodAllCard: {
    flexDirection: "row",
    alignItems: "center",
    gap: 12,
    paddingVertical: 13,
    paddingHorizontal: 15,
    borderRadius: 14,
    borderWidth: 1,
    borderColor: C.line,
    backgroundColor: "#F8FAFD",
  },
  periodAllCardActive: {
    borderColor: C.teal,
    backgroundColor: "#ECF8F4",
  },
  periodAllTitle: {
    color: C.ink,
    fontSize: 15,
    fontWeight: "700",
  },
  yearGroup: {
    marginTop: 14,
    gap: 8,
  },
  yearLabel: {
    color: C.muted,
    fontSize: 12,
    fontWeight: "800",
    letterSpacing: 0.8,
  },
  monthGrid: {
    flexDirection: "row",
    flexWrap: "wrap",
    gap: 8,
  },
  monthTile: {
    width: "31%",
    paddingVertical: 11,
    paddingHorizontal: 8,
    borderRadius: 12,
    borderWidth: 1,
    borderColor: C.line,
    backgroundColor: C.white,
    alignItems: "center",
    justifyContent: "center",
    gap: 2,
  },
  monthTileActive: {
    backgroundColor: C.teal,
    borderColor: C.teal,
  },
  monthTileText: {
    color: C.ink,
    fontSize: 13,
    fontWeight: "700",
  },
  monthTileTextActive: {
    color: C.white,
  },
  monthTileSub: {
    color: C.muted,
    fontSize: 10,
    fontWeight: "600",
  },
  trendToggleRow: {
    flexDirection: "row",
    backgroundColor: "#F2F5FA",
    borderRadius: 12,
    padding: 3,
    gap: 3,
  },
  trendToggleBtn: {
    flex: 1,
    paddingVertical: 7,
    borderRadius: 9,
    alignItems: "center",
  },
  trendToggleBtnActive: {
    backgroundColor: C.white,
  },
  trendToggleText: {
    color: C.muted,
    fontSize: 12,
    fontWeight: "700",
  },
  trendToggleTextActive: {
    color: C.ink,
  },
  trendAvgBadge: {
    flexDirection: "row",
    alignItems: "center",
    gap: 6,
    backgroundColor: "#ECF8F4",
    paddingVertical: 6,
    paddingHorizontal: 10,
    borderRadius: 999,
  },
  trendAvgText: {
    color: C.teal,
    fontSize: 11,
    fontWeight: "700",
  },
  trendResetBadge: {
    backgroundColor: "#F1F5FA",
    paddingVertical: 6,
    paddingHorizontal: 10,
    borderRadius: 999,
  },
  trendResetText: {
    color: C.ink,
    fontSize: 11,
    fontWeight: "700",
  },
  chartWrap: {
    position: "relative",
  },
  chartYLabels: {
    flexDirection: "row",
    justifyContent: "space-between",
    marginBottom: 2,
  },
  chartYText: {
    color: "#9AA7B8",
    fontSize: 10,
    fontWeight: "600",
  },
  trendStatsRow: {
    flexDirection: "row",
    alignItems: "center",
    backgroundColor: "#F8FAFD",
    borderRadius: 14,
    borderWidth: 1,
    borderColor: C.line,
    paddingVertical: 11,
    paddingHorizontal: 14,
    gap: 12,
  },
  trendStatBox: {
    flex: 1,
    gap: 2,
  },
  trendStatDivider: {
    width: 1,
    height: 36,
    backgroundColor: C.line,
  },
  trendStatLabel: {
    color: C.teal,
    fontSize: 10,
    fontWeight: "800",
    letterSpacing: 0.6,
  },
  trendStatValue: {
    color: C.ink,
    fontSize: 14,
    fontWeight: "800",
  },
  trendStatSub: {
    color: C.muted,
    fontSize: 11,
    fontWeight: "600",
  },
  heroDeltaPill: {
    alignSelf: "flex-start",
    borderRadius: 999,
    paddingHorizontal: 10,
    paddingVertical: 4,
    marginTop: 4,
  },
  heroDeltaPos: {
    backgroundColor: "#145C4E",
  },
  heroDeltaNeg: {
    backgroundColor: "#5C2A2A",
  },
  heroDeltaText: {
    fontSize: 12,
    fontWeight: "700",
  },
  heroDeltaTextPos: {
    color: "#98F5D8",
  },
  heroDeltaTextNeg: {
    color: "#FFC2BD",
  },
});
