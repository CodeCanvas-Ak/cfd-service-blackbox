import type { BlackboxScenario } from "../../api/types";
import { ScenarioCard } from "./ScenarioCard";
export function ScenarioList({ scenarios }: { scenarios: BlackboxScenario[] }) { return <div className="scenario-list">{scenarios.map((scenario) => <ScenarioCard key={scenario.id} scenario={scenario} />)}</div>; }
