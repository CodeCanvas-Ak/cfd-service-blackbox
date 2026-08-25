import type { BlackboxAssertion } from "../../api/types";
import { getAssertionLabel } from "../../constants/testContract";
export function AssertionList({ assertions }: { assertions?: BlackboxAssertion[] }) { return <ul>{assertions?.length ? assertions.map((assertion, index) => <li key={`${assertion.name}-${index}`}>{assertion.passed ? "通过" : "未通过"} · {getAssertionLabel(assertion.name)}</li>) : <li>暂无断言摘要。</li>}</ul>; }
