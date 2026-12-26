import { describe, expect, it } from 'vitest';
import { mergeLocations, parseLocationsCsv } from '../lib/locationsCsv';

describe('parseLocationsCsv (docs/11 M-292)', () => {
  it('reads columns by header, splits ranges and skips rows without a name', () => {
    const { rows, skipped } = parseLocationsCsv('﻿Name,City,Country,Subnets,Egress\r\n"Hanoi, HQ",Hanoi,VN,10.1.0.0/16;10.2.0.0/16,203.0.113.0/24\r\n,x,y,,\r\nSaigon,,,10.3.0.0/16,\r\n');
    expect(rows).toEqual([
      { name: 'Hanoi, HQ', city: 'Hanoi', country: 'VN', subnets: ['10.1.0.0/16', '10.2.0.0/16'], egressRanges: ['203.0.113.0/24'] },
      { name: 'Saigon', city: null, country: null, subnets: ['10.3.0.0/16'], egressRanges: [] },
    ]);
    expect(skipped).toEqual([3]);
  });

  it('reads tab-separated files too', () => {
    expect(parseLocationsCsv('location\tsubnet\nBranch\t192.168.1.0/24').rows[0]).toMatchObject({ name: 'Branch', subnets: ['192.168.1.0/24'] });
  });

  it('reads what Excel saves where the comma is the decimal sign, ranges quoted or separated by spaces', () => {
    const { rows, skipped } = parseLocationsCsv('name;city;country;subnets;egress\r\nHà Nội;Hà Nội;VN;"10.1.0.0/16;10.2.0.0/16";\r\n;x;;;\r\nHuế;;;10.3.0.0/16 10.4.0.0/16;\r\n');
    expect(rows.map((r) => [r.name, r.subnets])).toEqual([['Hà Nội', ['10.1.0.0/16', '10.2.0.0/16']], ['Huế', ['10.3.0.0/16', '10.4.0.0/16']]]);
    expect(skipped).toEqual([3]);
  });

  it('replaces a location of the same name and keeps its id', () => {
    const merged = mergeLocations([{ id: 'a', name: 'HQ', city: null, country: null, subnets: [], egressRanges: [] }], [
      { name: 'hq', city: 'Hanoi', country: null, subnets: ['10.0.0.0/8'], egressRanges: [] },
      { name: 'New', city: null, country: null, subnets: [], egressRanges: [] },
    ]);
    expect(merged.map((m) => [m.id ?? null, m.name])).toEqual([['a', 'hq'], [null, 'New']]);
  });
});
