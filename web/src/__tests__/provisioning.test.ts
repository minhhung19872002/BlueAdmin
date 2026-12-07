import { waitingOn, type ProductProvisioning } from '../api/users';

const row = (product: string, state: string): ProductProvisioning =>
  ({ product, name: product, state: { ok: true, state: 'Ok', value: { state } } }) as unknown as ProductProvisioning;

describe('provisioning wait (lesson 4)', () => {
  it('waits on a product still setting up', () => {
    expect(waitingOn([row('MAIL', 'PENDING')], []).map((p) => p.product)).toEqual(['MAIL']);
  });

  it('waits on a product that has not picked up a licence just assigned', () => {
    const data = [row('MAIL', 'NOT_LICENSED'), row('CHAT', 'NOT_LICENSED'), row('DRIVE', 'PROVISIONED')];
    expect(waitingOn(data, ['MAIL', 'DRIVE']).map((p) => p.product)).toEqual(['MAIL']);
  });

  it('does not wait on a product the person has no licence for', () => {
    expect(waitingOn([row('CHAT', 'NOT_LICENSED')], [])).toEqual([]);
  });
});
