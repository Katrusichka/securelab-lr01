// No credentials or principal are written to browser storage or to the console.
const result = document.querySelector("#result");
const state = document.querySelector("#state");
const profile = document.querySelector("#profile");
const sent = document.querySelector("#sent");

// Cookies are sent only to the same origin.
function apiFetch(path, options = {}) {
  return fetch(path, { ...options, credentials: "same-origin" });
}

function postJson(path, body) {
  return apiFetch(path, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(body)
  });
}

function showState(value) {
  state.textContent = { active: "Сеанс активний", anonymous: "Не ввійшли", unknown: "Стан невідомий" }[value];
}

function addField(name, value) {
  const term = document.createElement("dt");
  const description = document.createElement("dd");
  term.textContent = name;
  description.textContent = value;
  profile.append(term, description);
}

// Shows only the status, the title and the field names of a problem response.
async function describeError(response) {
  if (response.status === 429) return "429: забагато спроб входу, спробуйте пізніше";
  const problem = await response.json().catch(() => null);
  const fields = problem?.errors ? ` (${Object.keys(problem.errors).join(", ")})` : "";
  return `${response.status}: ${problem?.title ?? "помилка"}${fields}`;
}

async function refreshSessionState() {
  const response = await apiFetch("/api/auth/session-check");
  showState(response.status === 204 ? "active" : response.status === 401 ? "anonymous" : "unknown");
  return response.status;
}

async function loadProfile() {
  const response = await apiFetch("/api/me");
  profile.replaceChildren();
  if (response.ok && response.headers.get("Content-Type")?.includes("application/json")) {
    const data = await response.json();
    addField("userId", data.userId);
    addField("userName", data.userName);
    addField("displayName", data.displayName);
    showState("active");
  } else {
    showState(response.status === 401 ? "anonymous" : "unknown");
  }
  return response.status;
}

function onSubmit(selector, handler) {
  document.querySelector(selector).addEventListener("submit", async event => {
    event.preventDefault();
    const form = event.currentTarget;
    try {
      await handler(form, Object.fromEntries(new FormData(form)));
    } catch {
      result.textContent = "Помилка мережі або обробки відповіді";
      showState("unknown");
    }
  });
}

onSubmit("#register", async (form, data) => {
  try {
    const response = await postJson("/api/auth/register", data);
    result.textContent = response.status === 201
      ? "Register: 201. Тепер увійдіть."
      : `Register: ${await describeError(response)}`;
  } finally {
    form.elements.password.value = "";
  }
});

onSubmit("#login", async (form, data) => {
  try {
    const response = await postJson("/api/auth/login", data);
    if (response.status !== 204) {
      result.textContent = `Login: ${await describeError(response)}`;
      return;
    }
    await refreshSessionState();
    result.textContent = `Login: 204. GET /api/me: ${await loadProfile()}`;
  } finally {
    form.elements.password.value = "";
  }
});

// The request has no owner, role, status or id: the server assigns them.
onSubmit("#incident", async (form, data) => {
  const body = {
    title: data.title,
    description: data.description,
    severity: data.severity,
    occurredAtUtc: new Date(data.occurredAtUtc).toISOString()
  };
  sent.textContent = Object.keys(body).join(", ");
  const response = await postJson("/api/incidents", body);
  if (response.status !== 201) {
    result.textContent = `Create: ${await describeError(response)}`;
    return;
  }
  const created = await response.json();
  result.textContent = `Create: 201. id=${created.id}; status=${created.status}; severity=${created.severity}`;
});

document.querySelector("#me").addEventListener("click", async () => {
  result.textContent = `GET /api/me: ${await loadProfile()}`;
});

document.querySelector("#logout").addEventListener("click", async () => {
  const response = await apiFetch("/api/auth/logout", { method: "POST" });
  if (response.status !== 204) {
    result.textContent = `Logout: ${response.status}`;
    await refreshSessionState();
    return;
  }
  profile.replaceChildren();
  sent.textContent = "";
  document.querySelector("#incident").reset();
  result.textContent = `Logout: 204. Повторний GET /api/me: ${await loadProfile()}`;
});

refreshSessionState()
  .then(status => status === 204 ? loadProfile() : null)
  .catch(() => showState("unknown"));
