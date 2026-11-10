from pathlib import Path
import pandas as pd,json
from decimal import Decimal, ROUND_HALF_UP
import sys
root=Path.cwd()
d=pd.read_excel(sys.argv[1],engine='openpyxl',dtype={'InvoiceNo':str,'StockCode':str,'CustomerID':str})
labels=pd.Series('adjustment',index=d.index)
non_merch=d.StockCode.str.upper().isin(['POST','DOT','C2','D','M','S','BANK CHARGES','AMAZONFEE','CRUK','B']) | d.StockCode.str.lower().str.startswith('gift_')
sale=d.InvoiceNo.str.match(r'^\d{6}$') & (d.Quantity>0)
credit=d.InvoiceNo.str.match(r'^[Cc]\d{6}$') & (d.Quantity<0)
labels[sale]='sale'; labels[credit]='credit'
labels[non_merch]='non_merchandise'
labels[(d.UnitPrice<=0)|(d.Quantity==0)|d.Description.fillna('').str.strip().eq('')]='non_revenue'
labels[d.duplicated()]='duplicate'
d['classification']=labels
d=d[labels.isin(['sale','credit'])].copy()
d['cents']=[int((Decimal(int(q))*Decimal(str(p))).quantize(Decimal('.01'),rounding=ROUND_HALF_UP)*100) for q,p in zip(d.Quantity,d.UnitPrice)]
def totals(frame):
 s=frame[frame.classification.eq('sale')]; c=frame[frame.classification.eq('credit')]
 return {'grossSales':int(s.cents.sum())/100,'credits':-int(c.cents.sum())/100,'netSales':int(frame.cents.sum())/100,'invoiceCount':int(s.InvoiceNo.nunique()),'customerCount':int(s.CustomerID.nunique()),'unitsSold':int(s.Quantity.sum()),'anonymousSaleLines':int(s.CustomerID.isna().sum())}
reports={'all':totals(d)}
for period,group in d.groupby(d.InvoiceDate.dt.strftime('%Y-%m')): reports[period]=totals(group)
result={'sourceRows':len(labels),'classifications':labels.value_counts().to_dict(),'eligibleRows':len(d),'reports':reports}
(root/'independent-reference.json').write_text(json.dumps(result,indent=2))
print(json.dumps(result),flush=True)
