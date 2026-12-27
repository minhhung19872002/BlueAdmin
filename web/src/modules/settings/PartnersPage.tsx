import { useState } from 'react';
import { App, Button, Drawer, Space, Table, Tabs, Tag, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import { useNavigate } from 'react-router-dom';
import { usePartnerAdmin, usePartners, type Customer, type CustomerInvitation, type Partner, type PartnerPerson } from '../../api/partners';
import { useWhen } from '../../app/when';
import { Fact, Facts } from '../../components/Facts';
import { errorText } from '../../components/Gated';
import { Loaded } from '../../components/Loaded';
import { SourceState } from '../../components/SourceState';
import { CustomerPeopleDrawer, InviteCustomerDrawer } from './PartnerForms';

const useRoleName = () => {
  const { t } = useTranslation();
  return (code: string) => t(`roles.name.${code}`, { defaultValue: code });
};

/**
 * Settings › Partner relationships (docs/11 M-206, M-207): the partners that manage this organization, with the roles it accepted, and the
 * organizations this one manages as a partner.
 */
export function PartnersPage() {
  const { t } = useTranslation();
  const { message, modal } = App.useApp();
  const { moment } = useWhen();
  const navigate = useNavigate();
  const roleName = useRoleName();
  const q = usePartners();
  const admin = usePartnerAdmin();
  const [open, setOpen] = useState<{ side: 'partner' | 'customer'; id: string }>();
  const [inviting, setInviting] = useState(() => hasKept('partner-invite'));
  const [people, setPeople] = useState<string | undefined>(() => (hasKept('partner-people') ? 'kept' : undefined));
  const d = q.data;
  const fail = (e: unknown) => void message.error(errorText(t, e));
  const partner = open?.side === 'partner' ? d?.partners.value?.find((p) => p.id === open.id) : undefined;
  const customer = open?.side === 'customer' ? d?.customers.value?.find((c) => c.id === open.id) : undefined;
  const ofPeople = people === undefined ? undefined : people === 'kept' ? 'kept' : d?.customers.value?.find((c) => c.id === people);

  const ask = (title: string, body: string, ok: string, act: () => Promise<unknown>, said: string) =>
    modal.confirm({
      title,
      content: body,
      okText: ok,
      okButtonProps: { danger: true },
      cancelText: t('home.cancel'),
      onOk: () => act().then(() => void message.success(said), fail),
    });

  const status = (r: Partner | Customer) => <Tag color={r.status === 'ACTIVE' ? 'success' : 'default'}>{t(`partners.status.${r.status}`)}</Tag>;
  const roles = (list: string[]) => list.map(roleName).join(', ');
  const columns = <T extends Partner | Customer>(side: 'partner' | 'customer', who: (r: T) => string) => [
    {
      title: t(`partners.col.${side}`),
      key: 'who',
      render: (_: unknown, r: T) => (
        <Button type="link" className="ba-link-cell" onClick={() => setOpen({ side, id: r.id })}>
          {who(r)}
        </Button>
      ),
    },
    { title: t('partners.col.name'), dataIndex: 'name' },
    { title: t('partners.col.roles'), key: 'roles', render: (_: unknown, r: T) => roles(r.roles) || t('common.none') },
    { title: t('partners.col.status'), key: 'status', render: (_: unknown, r: T) => status(r) },
    { title: t('partners.col.ends'), key: 'ends', render: (_: unknown, r: T) => moment(r.endedAt ?? r.endsAt) },
  ];

  const facts = (r: Partner | Customer, domain: string | null) => (
    <Facts>
      <Fact label={t('partners.col.name')}>{r.name}</Fact>
      <Fact label={t('partners.domain')}>{domain ?? t('common.none')}</Fact>
      <Fact label={t('partners.col.status')}>
        {status(r)}
        {r.endedBy && t(`partners.endedBy.${r.endedBy}`)}
      </Fact>
      <Fact label={t('partners.accepted')}>{moment(r.acceptedAt)}</Fact>
      <Fact label={t(r.endedAt ? 'partners.ended' : 'partners.col.ends')}>{moment(r.endedAt ?? r.endsAt)}</Fact>
    </Facts>
  );
  const peopleTable = (list: PartnerPerson[]) => (
    <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('partners.people')}>
      <Table<PartnerPerson>
        size="small"
        rowKey="userPrincipalName"
        pagination={false}
        dataSource={list}
        locale={{ emptyText: t('partners.noPeople') }}
        columns={[
          { title: t('partners.person'), key: 'person', render: (_, p) => `${p.displayName} (${p.userPrincipalName})` },
          { title: t('partners.col.roles'), key: 'roles', render: (_, p) => roles(p.roles) },
          { title: t('partners.lastSignIn'), key: 'last', render: (_, p) => (p.lastSignInAt ? moment(p.lastSignInAt) : t('partners.never')) },
        ]}
      />
    </div>
  );

  const invitationActions = (i: CustomerInvitation) =>
    d?.canEdit && i.status === 'PENDING' ? (
      <Button
        size="small"
        aria-label={t('partners.withdrawName', { name: i.name })}
        onClick={() => ask(t('partners.withdrawTitle', { name: i.name }), t('partners.withdrawBody'), t('partners.withdraw'), () => admin.withdraw.mutateAsync(i.id), t('partners.withdrawn'))}
      >
        {t('partners.withdraw')}
      </Button>
    ) : null;

  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.settings.partners')}
      </Typography.Title>
      <Typography.Paragraph>{t('partners.intro')}</Typography.Paragraph>
      <Loaded query={q}>
        {d && (
          <Tabs
            items={[
              {
                key: 'partners',
                label: t('partners.tab.partners'),
                children: !d.partners.ok ? (
                  <SourceState result={d.partners} systemName={t('systems.ID')} onRetry={() => void q.refetch()} />
                ) : (
                  <Space orientation="vertical" className="ba-full">
                    <Typography.Paragraph>{t('partners.partnersHelp')}</Typography.Paragraph>
                    {d.canEdit && <Button onClick={() => navigate('/settings/partners/accept')}>{t('partners.haveLink')}</Button>}
                    <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('partners.tab.partners')}>
                      <Table<Partner> rowKey="id" pagination={false} dataSource={d.partners.value ?? []} locale={{ emptyText: t('partners.noPartners') }} columns={columns<Partner>('partner', (r) => r.partnerName)} />
                    </div>
                  </Space>
                ),
              },
              {
                key: 'customers',
                label: t('partners.tab.customers'),
                children: !d.customers.ok ? (
                  <SourceState result={d.customers} systemName={t('systems.ID')} onRetry={() => void q.refetch()} />
                ) : (
                  <Space orientation="vertical" className="ba-full">
                    <Typography.Paragraph>{t('partners.customersHelp')}</Typography.Paragraph>
                    {d.canEdit && (
                      <Button type="primary" onClick={() => setInviting(true)}>
                        {t('partners.invite')}
                      </Button>
                    )}
                    <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('partners.tab.customers')}>
                      <Table<Customer>
                        rowKey="id"
                        pagination={false}
                        dataSource={d.customers.value ?? []}
                        locale={{ emptyText: t('partners.noCustomers') }}
                        columns={[
                          ...columns<Customer>('customer', (r) => r.customerName),
                          {
                            title: '',
                            key: 'enter',
                            render: (_: unknown, r: Customer) =>
                              d.mine.includes(r.id) && (
                                <Button size="small" href={`/partner/${encodeURIComponent(r.id)}`} aria-label={t('partners.enterName', { name: r.customerName })}>
                                  {t('partners.enter')}
                                </Button>
                              ),
                          },
                        ]}
                      />
                    </div>
                    <Typography.Title level={2} className="ba-h2">
                      {t('partners.invitations')}
                    </Typography.Title>
                    {!d.invitations.ok ? (
                      <SourceState result={d.invitations} systemName={t('systems.ID')} onRetry={() => void q.refetch()} />
                    ) : (
                      <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('partners.invitations')}>
                        <Table<CustomerInvitation>
                          rowKey="id"
                          pagination={false}
                          dataSource={d.invitations.value ?? []}
                          locale={{ emptyText: t('partners.noInvitations') }}
                          columns={[
                            { title: t('partners.col.name'), dataIndex: 'name' },
                            { title: t('partners.col.roles'), key: 'roles', render: (_, i) => roles(i.roles) },
                            { title: t('partners.duration'), key: 'days', render: (_, i) => t('partners.days', { count: i.days }) },
                            { title: t('partners.col.status'), key: 'status', render: (_, i) => t(`partners.invitationStatus.${i.status}`) },
                            { title: t('partners.linkUntil'), key: 'until', render: (_, i) => moment(i.expiresAt) },
                            { title: '', key: 'actions', render: (_, i) => invitationActions(i) },
                          ]}
                        />
                      </div>
                    )}
                  </Space>
                ),
              },
            ]}
          />
        )}
      </Loaded>
      {partner && (
        <Drawer open size={640} title={partner.partnerName} onClose={() => setOpen(undefined)}>
          {facts(partner, partner.partnerDomain)}
          <Typography.Title level={3} className="ba-h2">
            {t('partners.rolesTitle')}
          </Typography.Title>
          <ul className="ba-role-list">
            {partner.roles.map((r) => (
              <li key={r}>
                <Space>
                  {roleName(r)}
                  {d?.canEdit && partner.status === 'ACTIVE' && (
                    <Button
                      size="small"
                      danger
                      aria-label={t('partners.removeRoleName', { role: roleName(r) })}
                      onClick={() =>
                        ask(
                          t('partners.removeRoleTitle', { role: roleName(r), name: partner.partnerName }),
                          t(partner.roles.length === 1 ? 'partners.removeLastRole' : 'partners.atOnce'),
                          t('partners.removeRole'),
                          () => admin.removeRole.mutateAsync({ id: partner.id, role: r }),
                          t('partners.roleRemoved'),
                        )
                      }
                    >
                      {t('partners.removeRole')}
                    </Button>
                  )}
                </Space>
              </li>
            ))}
          </ul>
          <Typography.Title level={3} className="ba-h2">
            {t('partners.people')}
          </Typography.Title>
          {peopleTable(partner.people)}
          {d?.canEdit && partner.status === 'ACTIVE' && (
            <Button
              danger
              className="ba-gap"
              onClick={() => ask(t('partners.endTitle', { name: partner.partnerName }), t('partners.atOnce'), t('partners.end'), () => admin.end.mutateAsync(partner.id), t('partners.endedDone'))}
            >
              {t('partners.end')}
            </Button>
          )}
        </Drawer>
      )}
      {customer && (
        <Drawer open size={640} title={customer.customerName} onClose={() => setOpen(undefined)}>
          {facts(customer, customer.customerDomain)}
          <Typography.Title level={3} className="ba-h2">
            {t('partners.rolesTitle')}
          </Typography.Title>
          <Typography.Paragraph>{roles(customer.roles) || t('common.none')}</Typography.Paragraph>
          <Typography.Title level={3} className="ba-h2">
            {t('partners.people')}
          </Typography.Title>
          {peopleTable(customer.people)}
          {d?.canEdit && customer.status === 'ACTIVE' && (
            <Space wrap className="ba-gap">
              <Button type="primary" onClick={() => setPeople(customer.id)}>
                {t('partners.choosePeople')}
              </Button>
              <Button onClick={() => void navigator.clipboard.writeText(`${window.location.origin}/partner/${customer.id}`).then(() => message.success(t('partners.copied')), fail)}>{t('partners.copyEnter')}</Button>
              <Button
                danger
                onClick={() => ask(t('partners.leaveTitle', { name: customer.customerName }), t('partners.leaveBody'), t('partners.leave'), () => admin.endCustomer.mutateAsync(customer.id), t('partners.endedDone'))}
              >
                {t('partners.leave')}
              </Button>
            </Space>
          )}
        </Drawer>
      )}
      {inviting && d && <InviteCustomerDrawer roles={d.delegableRoles} onClose={() => setInviting(false)} />}
      {ofPeople && d && <CustomerPeopleDrawer customer={ofPeople === 'kept' ? undefined : ofPeople} customers={d.customers.value ?? []} onClose={() => setPeople(undefined)} />}
    </div>
  );
}

/** A form that was left for a fresh sign-in opens again by itself. */
function hasKept(name: string): boolean {
  try {
    return sessionStorage.getItem('ba-kept-form:' + name) !== null;
  } catch {
    return false;
  }
}
