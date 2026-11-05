export const salesHeader =
  "order_number,line_number,ordered_at,customer_code,sku,product_name,quantity,unit_price,discount_amount,status,refund_amount";
export const salesTemplate =
  salesHeader +
  "\nDEMO-1001,1,2026-01-10T14:30:00+03:00,C001,SKU-01,Örnek ürün,2,150.00,10.00,paid,20.00\n";
// Explicitly fictional, opt-in onboarding fixture. Never mixed into a real import.
export const sampleSales =
  salesHeader +
  `
ORNEK-1001,1,2026-01-10T14:30:00+03:00,C001,KUPA-01,Seramik kupa,2,150.00,10.00,paid,0.00
ORNEK-1001,2,2026-01-10T14:30:00+03:00,C001,DEFTER-01,Noktalı defter,1,100.00,0.00,paid,0.00
ORNEK-1002,1,2026-01-25T11:00:00+03:00,C002,CANTA-01,Bez çanta,1,200.00,0.00,paid,0.00
ORNEK-1003,1,2026-02-02T09:00:00+03:00,C001,KUPA-01,Seramik kupa,1,150.00,0.00,paid,50.00
ORNEK-1004,1,2026-02-12T17:00:00+03:00,,DEFTER-01,Noktalı defter,2,100.00,20.00,paid,0.00
ORNEK-1005,1,2026-02-15T12:00:00+03:00,C003,CANTA-01,Bez çanta,1,200.00,0.00,cancelled,0.00
ORNEK-1006,1,2026-03-03T10:00:00+03:00,C002,KUPA-01,Seramik kupa,2,150.00,0.00,paid,0.00
ORNEK-1007,1,2026-03-08T16:00:00+03:00,C003,DEFTER-01,Noktalı defter,1,100.00,0.00,pending,0.00
`;
