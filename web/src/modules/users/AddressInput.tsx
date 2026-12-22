import { Form, Input, Select, Space } from 'antd';
import { useTranslation } from 'react-i18next';
import { useDomains } from '../../api/users';

export interface AddressParts {
  userNameLocalPart: string;
  domain: string;
}

/** name @ verified domain, as two form fields (AddressParts). */
export function AddressInput({ label, domainLabel }: { label: string; domainLabel: string }) {
  const { t } = useTranslation();
  const domains = useDomains();
  const verified = domains.data?.ok ? (domains.data.value ?? []) : [];
  return (
    <Form.Item label={label} required>
      <Space.Compact block>
        <Form.Item
          name="userNameLocalPart"
          noStyle
          rules={[
            { required: true, message: t('users.required') },
            { pattern: /^[A-Za-z0-9][A-Za-z0-9._%+'-]*$/, message: t('error.user_name_invalid') },
          ]}
        >
          <Input aria-label={label} />
        </Form.Item>
        <Form.Item name="domain" noStyle rules={[{ required: true, message: t('users.required') }]}>
          <Select
            aria-label={domainLabel}
            className="ba-domain-select"
            loading={domains.isPending}
            options={verified.map((d) => ({ value: d.name, label: `@${d.unicodeName ?? d.name}` }))}
          />
        </Form.Item>
      </Space.Compact>
    </Form.Item>
  );
}
