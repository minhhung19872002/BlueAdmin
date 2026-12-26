import { useState } from 'react';
import { App, Button, Checkbox, Form, Input, Modal, Rate, Typography } from 'antd';
import { MessageOutlined, QuestionCircleOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { useLocation } from 'react-router-dom';
import { useSubmitAdminFeedback } from '../api/feedbackAdmin';
import { errorText } from './Gated';

/** "Give feedback" about BlueAdmin itself (docs/11 M-018), at the foot of every page, next to "Need help?" (`onHelp`); the platform operators read it. */
export function GiveFeedback({ onHelp }: { onHelp?: () => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const location = useLocation();
  const submit = useSubmitAdminFeedback();
  const [open, setOpen] = useState(false);
  const [form] = Form.useForm<{ rating?: number; text?: string; contactAllowed?: boolean }>();
  return (
    <footer className="ba-footer">
      {onHelp && (
        <Button type="link" icon={<QuestionCircleOutlined />} onClick={onHelp}>
          {t('help.need')}
        </Button>
      )}
      <Button type="link" icon={<MessageOutlined />} onClick={() => setOpen(true)}>
        {t('giveFeedback.button')}
      </Button>
      <Modal
        open={open}
        title={t('giveFeedback.title')}
        okText={t('giveFeedback.send')}
        cancelText={t('home.cancel')}
        confirmLoading={submit.isPending}
        destroyOnHidden
        onCancel={() => setOpen(false)}
        onOk={() =>
          form.validateFields().then((v) =>
            submit
              .mutateAsync({ rating: v.rating || null, text: v.text?.trim() ?? '', page: location.pathname, contactAllowed: v.contactAllowed ?? false })
              .then(
                () => {
                  setOpen(false);
                  form.resetFields();
                  void message.success(t('giveFeedback.thanks'));
                },
                (e: unknown) => void message.error(errorText(t, e)),
              ),
          )
        }
      >
        <Typography.Paragraph type="secondary">{t('giveFeedback.help')}</Typography.Paragraph>
        <Form form={form} layout="vertical">
          <Form.Item name="rating" label={t('giveFeedback.rating')}>
            <Rate aria-label={t('giveFeedback.rating')} />
          </Form.Item>
          <Form.Item
            name="text"
            label={t('giveFeedback.text')}
            rules={[
              { max: 2000 },
              ({ getFieldValue }) => ({
                validator: (_, v?: string) => (v?.trim() || getFieldValue('rating') ? Promise.resolve() : Promise.reject(new Error(t('giveFeedback.empty')))),
              }),
            ]}
          >
            <Input.TextArea rows={5} showCount maxLength={2000} />
          </Form.Item>
          <Form.Item name="contactAllowed" valuePropName="checked">
            <Checkbox>{t('giveFeedback.contact')}</Checkbox>
          </Form.Item>
        </Form>
      </Modal>
    </footer>
  );
}
