import { useState } from "react";
import {
  Alert,
  App,
  Button,
  Card,
  Empty,
  Form,
  Input,
  Modal,
  Segmented,
  Space,
  Spin,
  Tag,
  Typography,
} from "antd";
import { useTranslation } from "react-i18next";
import { useWhen } from "../../app/when";
import {
  useCatalogReviews,
  useDecideCatalogReview,
  type CatalogReview,
} from "../../api/apps";
import { changedFrom } from "../../lib/catalogChange";
import { useDiscardGuard } from "../../lib/useDiscardGuard";
import { errorText } from "../../components/Gated";
import { Fact, Facts } from "../../components/Facts";
import { ErrorView } from "../../components/Pages";
import { SourceState } from "../../components/SourceState";

type Status = CatalogReview["status"];

/**
 * Platform operators review the apps publishers want in the catalog (B-30, BlueID 1.35) before any other organization sees them:
 * a look-alike app with a convincing name is the classic way to phish consent, so the redirect addresses and the publisher's domain
 * are shown next to what changed since the last approval.
 */
export function CatalogReviewsPage() {
  const { t } = useTranslation();
  const [status, setStatus] = useState<Status>("PENDING_REVIEW");
  const reviews = useCatalogReviews(status);
  const d = reviews.data;
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t("nav.operator.catalog")}
      </Typography.Title>
      <Typography.Paragraph type="secondary">
        {t("catalogReview.intro")}
      </Typography.Paragraph>
        <Segmented
          className="ba-pivot"
          aria-label={t("catalogReview.filter")}
          value={status}
          onChange={(v) => setStatus(v as Status)}
          options={(["PENDING_REVIEW", "LISTED", "REJECTED"] as const).map(
            (s) => ({ value: s, label: t(`catalogReview.status.${s}`) }),
          )}
        />
      {reviews.isError && (
        <ErrorView
          error={reviews.error}
          onRetry={() => void reviews.refetch()}
        />
      )}
      {reviews.isPending && <Spin />}
      {d && !d.ok && (
        <SourceState
          result={d}
          systemName={t("systems.ID")}
          onRetry={() => void reviews.refetch()}
        />
      )}
      {d?.ok && d.value && d.value.length === 0 && (
        <Empty description={t("catalogReview.none")} />
      )}
      <Space orientation="vertical" className="ba-full" size="large">
        {d?.ok &&
          d.value?.map((r) => <ReviewCard key={r.applicationId} r={r} />)}
      </Space>
    </div>
  );
}

function ReviewCard({ r }: { r: CatalogReview }) {
  const { t } = useTranslation();
  const { moment } = useWhen();
  const { message, modal } = App.useApp();
  const decide = useDecideCatalogReview();
  const [rejecting, setRejecting] = useState(false);
  const p = r.previous;
  const tag = (before: string | undefined) =>
    before !== undefined && (
      <Tag color="warning">{t("catalogReview.changed", { before })}</Tag>
    );
  const changed = (
    now: string | string[] | null,
    before: string | string[] | null | undefined,
    optional = false,
  ) => {
    const was = p === null ? undefined : changedFrom(now, before, optional);
    return tag(was === null ? t("common.none") : was?.toString());
  };
  const approve = () =>
    modal.confirm({
      title: t("catalogReview.approveConfirm", { name: r.application }),
      content: t("catalogReview.approveHelp"),
      okText: t("catalogReview.approve"),
      onOk: () =>
        decide
          .mutateAsync({
            applicationId: r.applicationId,
            approve: true,
            name: r.application,
          })
          .then(
            () => void message.success(t("catalogReview.approved")),
            (e: unknown) => void message.error(errorText(t, e)),
          ),
    });
  return (
    <Card
      title={
        <Typography.Title level={2} className="ba-h3">
          {r.application}
        </Typography.Title>
      }
      extra={
        r.verifiedPublisher ? (
          <Tag color="success">
            {t("apps.catalog.verified", { domain: r.publisherDomain })}
          </Tag>
        ) : (
          <Tag color="warning">{t("apps.catalog.unverified")}</Tag>
        )
      }
    >
      {p === null && r.status === "PENDING_REVIEW" && (
        <Alert
          role="status"
          type="info"
          showIcon
          className="ba-gap"
          title={t("catalogReview.first")}
        />
      )}
      <Facts>
        <Fact label={t("apps.external.publisher")}>
          {r.publisher} {changed(r.publisher, p?.publisher)}
        </Fact>
        <Fact label={t("catalogReview.name")}>
          {r.application} {changed(r.application, p?.application)}
        </Fact>
        <Fact label={t("apps.listing.description")}>
          {r.description ?? "—"} {changed(r.description, p?.description, true)}
        </Fact>
        <Fact label={t("apps.catalog.category")}>
          {t(`apps.catalog.categories.${r.category}`)}{" "}
          {changed(r.category, p?.category) &&
            tag(t(`apps.catalog.categories.${p?.category}`))}
        </Fact>
        <Fact label={t("apps.catalog.permissions")}>
          {r.scopes.join(", ")} {changed(r.scopes, p?.scopes)}
        </Fact>
        <Fact label={t("catalogReview.redirectUris")}>
          {r.redirectUris.join(", ")} {changed(r.redirectUris, p?.redirectUris)}
        </Fact>
        <Fact label={t("apps.catalog.homepage")}>
          {r.homepageUrl ?? "—"} {changed(r.homepageUrl, p?.homepageUrl, true)}
        </Fact>
        <Fact label={t("apps.catalog.privacy")}>
          {r.privacyUrl ?? "—"} {changed(r.privacyUrl, p?.privacyUrl, true)}
        </Fact>
        <Fact label={t("apps.catalog.terms")}>
          {r.termsUrl ?? "—"} {changed(r.termsUrl, p?.termsUrl, true)}
        </Fact>
        <Fact label={t("catalogReview.submitted")}>
          {moment(r.submittedAt)}
        </Fact>
        {r.reviewReason && (
          <Fact label={t("catalogReview.reason")}>
            {r.reviewReason}
          </Fact>
        )}
      </Facts>
      {r.status === "PENDING_REVIEW" && (
        <Space wrap className="ba-pager">
          <Button
            type="primary"
            aria-label={t("catalogReview.approveOf", { name: r.application })}
            onClick={approve}
          >
            {t("catalogReview.approve")}
          </Button>
          <Button
            danger
            aria-label={t("catalogReview.rejectOf", { name: r.application })}
            onClick={() => setRejecting(true)}
          >
            {t("catalogReview.reject")}
          </Button>
        </Space>
      )}
      {rejecting && <Reject r={r} onClose={() => setRejecting(false)} />}
    </Card>
  );
}

function Reject({ r, onClose }: { r: CatalogReview; onClose: () => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const decide = useDecideCatalogReview();
  const [form] = Form.useForm<{ reason: string }>();
  const guard = useDiscardGuard(onClose);
  const submit = async () => {
    const v = await form.validateFields().catch(() => null);
    if (!v) return;
    decide
      .mutateAsync({
        applicationId: r.applicationId,
        approve: false,
        reason: v.reason.trim(),
        name: r.application,
      })
      .then(
        () => {
          void message.success(t("catalogReview.rejected"));
          guard.done();
        },
        (e: unknown) => void message.error(errorText(t, e)),
      );
  };
  return (
    <Modal
      open
      title={t("catalogReview.rejectTitle", { name: r.application })}
      onCancel={guard.close}
      onOk={() => void submit()}
      okText={t("catalogReview.reject")}
      okButtonProps={{ danger: true }}
      confirmLoading={decide.isPending}
    >
      <Form form={form} layout="vertical" onValuesChange={guard.changed}>
        <Form.Item
          name="reason"
          label={t("catalogReview.reasonLabel")}
          rules={[
            {
              required: true,
              whitespace: true,
              message: t("catalogReview.reasonRule"),
            },
            { max: 500 },
          ]}
        >
          <Input.TextArea rows={3} maxLength={500} showCount />
        </Form.Item>
      </Form>
    </Modal>
  );
}
