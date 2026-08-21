import type { BlackboxScenario } from "../../api/types";
import { ScenarioCard } from "./ScenarioCard";
export function ScenarioList({ scenarios, onRun }: { scenarios: BlackboxScenario[]; onRun: (id: string) => void }) { return <div className="scenario-list">{scenarios.map((scenario) => <ScenarioCard key={scenario.id} scenario={scenario} onRun={onRun} />)}</div>; }
