"use strict";
let generation = 0;
let profileRevision = -1;
let editorDirty = false;
let lastProfile = [];
let profileEditable = false;
let confirmationId = null;
let confirmationAnswered = false;
let confirmationTimer = null;
let updateConfirmationId = null;
let updateConfirmationAnswered = false;
let navigationRevision = 0;
let replaceCommand = null;
let submittedDraft = null;
let profileMonitorRevision = -1;
let inputTestId = null;
let inputTestState = null;
let modelDialogState = null;
const send = message => window.chrome.webview.postMessage(message);
const monitors = document.getElementById("monitors");
const inputs = document.getElementById("inputs");
const byId = id => document.getElementById(id);
function showTab(tab) {
  for (const [name, id] of [["general", "general"], ["inputs", "input-settings"],
    ["advanced", "model-settings"], ["diagnostics", "advanced"]]) {
    byId(id).hidden = name !== tab;
  }
  byId("advanced-nav").hidden = tab === "general";
  for (const button of document.querySelectorAll("[data-tab]"))
    button.setAttribute("aria-pressed", String(button.dataset.tab === (tab === "general" ? "general" : "advanced")));
  for (const button of document.querySelectorAll("[data-advanced-tab]"))
    button.setAttribute("aria-pressed", String(button.dataset.advancedTab === tab));
}
byId("settings").addEventListener("click", () => { byId("home").hidden = true; byId("settings-view").hidden = false; showTab("general"); });
byId("back").addEventListener("click", () => { byId("settings-view").hidden = true; byId("home").hidden = false; });
document.querySelectorAll("[data-tab]").forEach(button => button.addEventListener("click", () => showTab(button.dataset.tab)));
document.querySelectorAll("[data-advanced-tab]").forEach(button => button.addEventListener("click", () => showTab(button.dataset.advancedTab)));
byId("manual-inputs").addEventListener("click", () => showTab("inputs"));
for (const [id, command] of [["startup", "setStartup"], ["confirmation", "setConfirmation"], ["logging", "setLogging"]]) {
  byId(id).addEventListener("change", event => send({ command, checked: event.target.checked, generation }));
}
for (const [id, command] of [["save-default", "saveDefault"], ["clear-default", "clearDefault"],
  ["read-diagnostics", "readDiagnostics"], ["updates", "checkUpdates"], ["open-log", "openLogFolder"],
  ["quit", "exit"], ["dismiss-error", "dismissError"], ["export-settings", "exportSettings"],
  ["browse-models", "browseModels"], ["retry-database", "retryModelDatabase"]]) {
  byId(id).addEventListener("click", () => send({ command, generation }));
}
function addInputRow(input) {
  const row = document.createElement("div");
  row.className = "input-editor-row";
  row.dataset.id = input.id;
  for (const [key, title] of [["name", "Input name"], ["value", "VCP 0x60 value"]]) {
    const label = document.createElement("label");
    label.textContent = title;
    const field = document.createElement("input");
    field.type = "text";
    field.value = input[key];
    field.dataset.field = key;
    if (key === "name") field.maxLength = 48;
    field.disabled = !profileEditable;
    field.addEventListener("input", markEdited);
    label.append(field);
    row.append(label);
  }
  const visible = document.createElement("label");
  const check = document.createElement("input");
  check.type = "checkbox";
  check.dataset.field = "visible";
  check.checked = input.visible;
  check.disabled = !profileEditable;
  check.addEventListener("change", markEdited);
  visible.append(check, " Show this input");
  row.append(visible);
  const evidence = document.createElement("p");
  evidence.textContent = input.evidence || "Not tested";
  row.append(evidence);
  const remove = document.createElement("button");
  remove.textContent = "Remove";
  remove.type = "button";
  remove.disabled = !profileEditable;
  remove.addEventListener("click", () => { row.remove(); markEdited(); });
  row.append(remove);
  byId("input-editor").append(row);
}
function markEdited() { editorDirty = true; byId("review-inputs").checked = false; }
function restoreInputs() {
  byId("input-editor").replaceChildren();
  lastProfile.forEach(addInputRow);
  editorDirty = false;
}
byId("add-input").addEventListener("click", () => {
  addInputRow({ id: "", name: "", value: "", visible: true, evidence: "Not tested" });
  markEdited();
});
byId("discard-inputs").addEventListener("click", () => { restoreInputs(); byId("review-inputs").checked = false; });
function currentDraft() {
  return [...byId("input-editor").children].map(row => ({
    id: row.dataset.id, name: row.querySelector('[data-field="name"]').value,
    value: row.querySelector('[data-field="value"]').value,
    visible: row.querySelector('[data-field="visible"]').checked
  }));
}
function sendInputDraft(command) {
  const rows = currentDraft();
  submittedDraft = { rows: JSON.stringify(rows), monitorRevision: profileMonitorRevision };
  const sentRows = command === "startInputTests" ? rows.map((row, index) => ({
    ...row, test: byId("input-editor").children[index].querySelector('[data-field="test"]').checked
  })) : rows;
  send({ command, generation, checked: byId("review-inputs").checked, inputs: sentRows });
}
byId("save-inputs").addEventListener("click", () => sendInputDraft("saveInputs"));
byId("query-inputs").addEventListener("click", () => sendInputDraft("queryInputs"));
byId("resume-tests").addEventListener("click", () => sendInputDraft("resumeInputTests"));
byId("save-custom-model").addEventListener("click", () => sendInputDraft("saveCustomModel"));
byId("apply-model").addEventListener("click", () => send({
  command: "applyModelProfile", generation, index: byId("model-profiles").selectedIndex
}));
for (const [id, command] of [["restore-inputs", "restoreInputs"],
  ["import-inputs", "importPreviousInputs"]]) {
  byId(id).addEventListener("click", () => {
    if (!editorDirty) { submittedDraft = { rows: JSON.stringify(currentDraft()), monitorRevision: profileMonitorRevision }; send({ command, generation }); return; }
    replaceCommand = { command, generation };
    byId("replace-dialog").showModal();
    byId("cancel-replace").focus();
  });
}
byId("cancel-replace").addEventListener("click", () => { replaceCommand = null; byId("replace-dialog").close(); });
byId("confirm-replace").addEventListener("click", () => {
  if (replaceCommand) { submittedDraft = { rows: JSON.stringify(currentDraft()), monitorRevision: profileMonitorRevision }; send(replaceCommand); }
  replaceCommand = null;
  byId("replace-dialog").close();
});
byId("replace-dialog").addEventListener("cancel", () => { replaceCommand = null; });
function respondToSwitch(accepted) {
  if (confirmationId === null || confirmationAnswered) return;
  confirmationAnswered = true;
  clearInterval(confirmationTimer);
  send({ command: "confirmInput", requestId: confirmationId, accepted, checked: byId("suppress-confirmation").checked });
  byId("switch-dialog").close();
}
byId("cancel-switch").addEventListener("click", () => respondToSwitch(false));
byId("confirm-switch").addEventListener("click", () => respondToSwitch(true));
byId("switch-dialog").addEventListener("cancel", event => { event.preventDefault(); respondToSwitch(false); });
function respondToUpdate(accepted) {
  if (updateConfirmationId === null || updateConfirmationAnswered) return;
  updateConfirmationAnswered = true;
  send({ command: "confirmUpdate", requestId: updateConfirmationId, accepted });
  byId("update-dialog").close();
}
byId("cancel-update").addEventListener("click", () => respondToUpdate(false));
byId("confirm-update").addEventListener("click", () => respondToUpdate(true));
byId("update-dialog").addEventListener("cancel", event => { event.preventDefault(); respondToUpdate(false); });
function updateTestControls() {
  if (!inputTestState) return;
  const index = inputTestState.sequential && inputTestState.activeIndex >= 0
    ? inputTestState.activeIndex : byId("test-candidate").selectedIndex;
  const candidate = inputTestState.candidates[index];
  const busy = inputTestState.running || inputTestState.stopping;
  const available = !busy && inputTestState.journalAvailable;
  const named = Boolean(byId("test-observation").value.trim());
  byId("test-candidate").disabled = busy || inputTestState.sequential;
  byId("test-recovery").disabled = busy;
  byId("test-observation").disabled = busy;
  byId("test-send").disabled = !available || inputTestState.completed || !inputTestState.connected || !candidate || !byId("test-recovery").checked;
  byId("test-worked").disabled = !available || inputTestState.completed || !candidate?.canConfirmWorked || !named;
  byId("test-failed").disabled = !available || inputTestState.completed || !candidate?.canConfirmFailed || !named;
  byId("test-apply").disabled = !available || !inputTestState.connected || !inputTestState.canApply;
  byId("test-apply").hidden = Boolean(inputTestState.sequential);
  byId("test-hide-failures").parentElement.hidden = Boolean(inputTestState.sequential);
  byId("test-skip").hidden = !inputTestState.sequential;
  byId("test-skip").disabled = !available || inputTestState.activeIndex < 0;
  byId("test-send").textContent = inputTestState.sequential
    ? inputTestState.completed ? "Validation finished" : inputTestState.activeIndex < 0 ? "Start testing all inputs" : "Retry this input" : "Test selected input";
  byId("test-worked").textContent = inputTestState.sequential ? "Yes, input changed - save" : "I saw this physical input";
  byId("test-failed").textContent = inputTestState.sequential ? "No change - remove" : "Confirmed no change";
  byId("test-stop").disabled = inputTestState.stopping;
  byId("test-status").textContent = [inputTestState.connected ? "" : "Connection changed. Testing is paused; stop and resume after reconnecting.",
    inputTestState.journalAvailable ? "" : "The test journal could not be saved. Testing is paused.",
    inputTestState.status, ...(candidate?.diagnostics || []), candidate ? `Result: ${candidate.outcome}` : ""]
    .filter(Boolean).join("\n");
}
for (const id of ["test-candidate", "test-recovery", "test-observation"]) {
  byId(id).addEventListener(id === "test-observation" ? "input" : "change", updateTestControls);
}
byId("test-send").addEventListener("click", () => send({ command: "sendInputTest", requestId: inputTestId,
  index: byId("test-candidate").selectedIndex, checked: byId("test-recovery").checked, generation }));
byId("test-skip").addEventListener("click", () => send({ command: "skipInputTest", requestId: inputTestId,
  index: byId("test-candidate").selectedIndex }));
for (const [id, accepted] of [["test-worked", true], ["test-failed", false]]) {
  byId(id).addEventListener("click", () => send({ command: "observeInputTest", requestId: inputTestId,
    index: byId("test-candidate").selectedIndex, accepted, observation: byId("test-observation").value }));
}
byId("test-apply").addEventListener("click", () => {
  submittedDraft = { rows: JSON.stringify(currentDraft()), monitorRevision: profileMonitorRevision };
  send({ command: "applyInputTests", requestId: inputTestId, checked: byId("test-hide-failures").checked });
});
function stopTests() { if (inputTestId !== null) send({ command: "stopInputTests", requestId: inputTestId }); }
byId("test-stop").addEventListener("click", stopTests);
byId("test-dialog").addEventListener("cancel", event => { event.preventDefault(); stopTests(); });
function updateModelForm() {
  if (!modelDialogState) return;
  byId("confirm-model").disabled = modelDialogState.naming
    ? !byId("manufacturer-name").value.trim() || !byId("model-name").value.trim()
    : !modelDialogState.recommendation && byId("library-model-choice").selectedIndex < 0;
}
byId("manufacturer-choice").addEventListener("change", () => {
  byId("library-model-choice").replaceChildren();
  for (const entry of modelDialogState?.options || [])
    if (entry.manufacturer === byId("manufacturer-choice").value)
      byId("library-model-choice").add(new Option(entry.model, String(entry.index)));
  byId("library-model-choice").selectedIndex = -1;
  updateModelForm();
});
byId("library-model-choice").addEventListener("change", updateModelForm);
byId("manufacturer-name").addEventListener("input", updateModelForm);
byId("model-name").addEventListener("input", updateModelForm);
function cancelModel() {
  if (modelDialogState) send({ command: "cancelModelDialog", requestId: modelDialogState.id });
}
byId("cancel-model").addEventListener("click", cancelModel);
byId("model-dialog").addEventListener("cancel", event => { event.preventDefault(); cancelModel(); });
byId("confirm-model").addEventListener("click", () => {
  if (!modelDialogState) return;
  byId("model-error").textContent = "";
  send(modelDialogState.naming
    ? { command: "nameLibraryModel", requestId: modelDialogState.id,
      manufacturer: byId("manufacturer-name").value, model: byId("model-name").value }
    : { command: "chooseLibraryModel", requestId: modelDialogState.id,
      index: modelDialogState.recommendation ? 0 : Number(byId("library-model-choice").value) });
});
document.getElementById("refresh").addEventListener("click", () => send({ command: "refresh" }));
monitors.addEventListener("change", () => send({ command: "selectMonitor", index: Number(monitors.value), generation }));
byId("model-monitor").addEventListener("change", event =>
  send({ command: "selectMonitor", index: Number(event.target.value), generation }));
window.chrome.webview.addEventListener("message", event => {
  const state = event.data;
  if (!Array.isArray(state.monitors)) {
    submittedDraft = null;
    document.getElementById("error").textContent = state.error;
    byId("error-panel").hidden = !state.error;
    if (modelDialogState) byId("model-error").textContent = state.error || "";
    return;
  }
  if (state.modelDialog) {
    if (modelDialogState?.id !== state.modelDialog.id) {
      modelDialogState = state.modelDialog;
      byId("model-title").textContent = modelDialogState.recommendation ? "New display type"
        : modelDialogState.naming ? "Save custom monitor model" : "Choose monitor model";
      byId("model-description").textContent = modelDialogState.recommendation || (modelDialogState.naming
        ? "Save a reusable local mapping. A custom model with the same manufacturer and name will be replaced."
        : "Choose the exact model from its documentation. Using this mapping replaces your saved inputs for the selected display, with a recovery backup. No input command is sent.");
      byId("confirm-model").textContent = modelDialogState.recommendation ? "Use recommended profile"
        : modelDialogState.naming ? "Save custom model" : "Use mapping";
      byId("cancel-model").textContent = modelDialogState.recommendation ? "No, choose manually" : "Cancel";
      byId("model-naming").hidden = !modelDialogState.naming;
      byId("model-browser").hidden = modelDialogState.naming || Boolean(modelDialogState.recommendation);
      byId("manufacturer-name").value = byId("model-name").value = "";
      byId("manufacturer-choice").replaceChildren();
      for (const name of new Set(modelDialogState.options.map(entry => entry.manufacturer)))
        byId("manufacturer-choice").add(new Option(name, name));
      byId("manufacturer-choice").selectedIndex = -1;
      byId("library-model-choice").replaceChildren();
      byId("model-error").textContent = "";
      updateModelForm();
      byId("model-dialog").showModal();
      byId("cancel-model").focus();
    }
  } else {
    modelDialogState = null;
    if (byId("model-dialog").open) byId("model-dialog").close();
  }
  generation = state.generation;
  if (state.navigationRevision && state.navigationRevision !== navigationRevision) {
    navigationRevision = state.navigationRevision;
    byId("home").hidden = true;
    byId("settings-view").hidden = false;
    showTab(state.settingsTab);
  }
  document.getElementById("error").textContent = state.error || "";
  byId("error-panel").hidden = !state.error;
  for (const selector of [monitors, byId("model-monitor")]) {
    selector.replaceChildren();
    if (state.selectedIndex < 0) {
      const placeholder = new Option(state.monitors.length ? "Choose a display" : "No monitor detected", "-1");
      placeholder.disabled = true;
      selector.add(placeholder);
    }
    state.monitors.forEach((name, index) => selector.add(new Option(name, String(index))));
    selector.value = String(state.selectedIndex);
    selector.disabled = !state.canSelect || !state.monitors.length;
  }
  document.getElementById("monitor-status").textContent = state.monitorStatus;
  document.getElementById("status").textContent = state.status;
  byId("settings-status").textContent = state.status;
  document.getElementById("refresh").disabled = !state.canRefresh;
  inputs.replaceChildren();
  state.inputs.forEach(item => {
    if (!item.visible) return;
    const button = document.createElement("button");
    button.className = "card";
    button.textContent = item.name;
    button.disabled = !item.enabled;
    button.addEventListener("click", () => send({ command: "switchInput", index: item.index, generation }));
    inputs.append(button);
  });
  document.getElementById("empty").textContent = state.emptyMessage;
  for (const [id, value, enabled] of [["startup", state.startup, state.canSetStartup],
    ["confirmation", state.askBeforeSwitching, state.canSetConfirmation],
    ["logging", state.logging, state.canSetLogging]]) {
    byId(id).checked = Boolean(value);
    byId(id).disabled = !enabled;
  }
  for (const [id, enabled] of [["save-default", state.canSaveDefault], ["clear-default", state.canClearDefault],
    ["read-diagnostics", state.canReadDiagnostics], ["updates", state.canCheckUpdates], ["open-log", state.canOpenLogFolder],
    ["export-settings", state.canExportSettings], ["browse-models", state.canBrowseModels],
    ["retry-database", state.canRetryModelDatabase], ["manual-inputs", state.canEditInputs]]) {
    byId(id).disabled = !enabled;
  }
  byId("model-profile-status").textContent = state.modelProfileStatus || "";
  byId("inquiry-result").textContent = state.inquiryResult || "";
  byId("model-profiles").replaceChildren();
  (state.modelProfiles || []).forEach((name, index) => byId("model-profiles").add(new Option(name, String(index))));
  byId("model-profiles").selectedIndex = state.selectedModelProfile;
  byId("model-profiles").disabled = byId("apply-model").disabled = !state.canChooseModel;
  for (const [id, value] of [["monitor-details", state.monitorDetails], ["diagnostic-summary", state.diagnosticSummary],
    ["diagnostic-log", state.diagnosticLog], ["logging-status", state.loggingStatus]]) byId(id).textContent = value || "";
  byId("version").textContent = state.version
    ? `Connected Display Input Selector · ${state.version}\nCreator: Jeffrey Strasser (jeffstrasser)\nArchitecture: ${state.architecture}\nhttps://github.com/jeffstrasser/odyssey-input-switcher`
    : "";
  byId("settings-version").textContent = state.version ? `Build version: ${state.version}` : "";
  if (state.confirmation) {
    if (confirmationId !== state.confirmation.id) {
      confirmationId = state.confirmation.id;
      confirmationAnswered = false;
      clearInterval(confirmationTimer);
      const afterSwitch = state.confirmation.previousInput !== null;
      byId("switch-title").textContent = `${afterSwitch ? "Keep" : "Switch to"} ${state.confirmation.inputName}?`;
      const description = `${state.confirmation.monitorName}\nVCP 0x60 = 0x${state.confirmation.value.toString(16).toUpperCase().padStart(4, "0")}\n\n`;
      if (afterSwitch) {
        const started = performance.now();
        const updateCountdown = () => {
          const seconds = Math.max(0, Math.ceil(10 - (performance.now() - started) / 1000));
          byId("switch-warning").textContent = `${description}Confirm within ${seconds} seconds or input 0x${state.confirmation.previousInput.toString(16).toUpperCase()} will be restored. If DDC/CI is disconnected, use the monitor's Source control to return.`;
        };
        updateCountdown();
        confirmationTimer = setInterval(updateCountdown, 100);
      } else {
        byId("switch-warning").textContent = `${description}Switching may disconnect this PC. Use the monitor's Source control to return if needed.`;
      }
      byId("suppression-label").textContent = afterSwitch ? "Don't confirm again for this input" : "Do not show me this again";
      byId("confirm-switch").textContent = afterSwitch ? "Keep input" : "Switch";
      byId("cancel-switch").textContent = afterSwitch ? "Switch back" : "Cancel";
      byId("suppress-confirmation").checked = false;
      byId("suppress-confirmation").disabled = !state.confirmation.canSuppress;
      if (!byId("switch-dialog").open) byId("switch-dialog").showModal();
      byId("cancel-switch").focus();
    }
  } else {
    confirmationId = null;
    confirmationAnswered = false;
    clearInterval(confirmationTimer);
    if (byId("switch-dialog").open) byId("switch-dialog").close();
  }
  if (state.updateConfirmation) {
    if (updateConfirmationId !== state.updateConfirmation.id) {
      updateConfirmationId = state.updateConfirmation.id;
      updateConfirmationAnswered = false;
      byId("update-description").textContent = `Version ${state.updateConfirmation.version} is available (installed: ${state.updateConfirmation.installedVersion}).\n\nDownload and install it now? The app will close and restart. Your settings will be kept.`;
      if (!byId("update-dialog").open) byId("update-dialog").showModal();
      byId("cancel-update").focus();
    }
  } else {
    updateConfirmationId = null;
    updateConfirmationAnswered = false;
    if (byId("update-dialog").open) byId("update-dialog").close();
  }
  profileEditable = Boolean(state.canEditInputs);
  byId("profile-explanation").textContent = state.profileExplanation || "";
  byId("add-input").disabled = byId("review-inputs").disabled = byId("save-inputs").disabled = !profileEditable;
  byId("query-inputs").disabled = !profileEditable;
  byId("save-custom-model").disabled = byId("resume-tests").disabled = !profileEditable;
  byId("restore-inputs").disabled = !state.canRestoreInputs;
  byId("import-inputs").disabled = !state.canImportPreviousInputs;
  if (state.profileRevision !== profileRevision) {
    if (editorDirty && profileRevision !== -1 &&
        (submittedDraft === null || submittedDraft.monitorRevision !== state.profileMonitorRevision ||
         submittedDraft.rows !== JSON.stringify(currentDraft()))) {
      byId("error").textContent = "The display or input settings changed; unsaved input edits were replaced.";
      byId("error-panel").hidden = false;
    }
    profileRevision = state.profileRevision;
    profileMonitorRevision = state.profileMonitorRevision;
    submittedDraft = null;
    lastProfile = state.profileInputs || [];
    restoreInputs();
    byId("review-inputs").checked = Boolean(state.profileReviewed);
  } else {
    if (state.error) submittedDraft = null;
    byId("input-editor").querySelectorAll("input, button").forEach(control => { control.disabled = !profileEditable; });
  }
  if (state.inputTests) {
    const newSession = inputTestId !== state.inputTests.id;
    inputTestId = state.inputTests.id;
    inputTestState = state.inputTests;
    const select = byId("test-candidate");
    const selected = inputTestState.sequential && inputTestState.activeIndex >= 0
      ? inputTestState.activeIndex : newSession ? 0 : Math.max(select.selectedIndex, 0);
    select.replaceChildren();
    inputTestState.candidates.forEach((candidate, index) => select.add(new Option(
      `${candidate.name} / ${candidate.value}: ${candidate.outcome} (${candidate.attempts} attempts)`, String(index))));
    select.selectedIndex = Math.min(selected, inputTestState.candidates.length - 1);
    if (newSession) {
      submittedDraft = null;
      byId("test-recovery").checked = false;
      byId("test-hide-failures").checked = false;
      byId("test-observation").value = "";
      if (!byId("test-dialog").open) byId("test-dialog").showModal();
      byId("test-stop").focus();
    }
    updateTestControls();
  } else {
    inputTestId = null;
    inputTestState = null;
    if (byId("test-dialog").open) byId("test-dialog").close();
  }
});
send({ command: "ready" });
