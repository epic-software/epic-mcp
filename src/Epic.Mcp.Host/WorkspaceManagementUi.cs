namespace Epic.Mcp.Host;

/// <summary>
/// Serves workspace management within the native loopback shell.
/// </summary>
internal static class WorkspaceManagementUi
{
    /// <summary>
    /// Provides a labeled catalog, confirmation dialog and two announcement regions.
    /// </summary>
    internal const string Markup = """
        <section id="workspace-management" hidden aria-labelledby="workspaces-heading">
          <h2 id="workspaces-heading" tabindex="-1">Workspaces</h2>
          <p id="workspace-status" role="status"></p>
          <ul id="workspace-list"></ul>
          <button id="workspace-refresh" type="button">Refresh workspaces</button>
          <dialog id="workspace-deletion" aria-labelledby="workspace-deletion-title" aria-describedby="workspace-deletion-description">
            <h2 id="workspace-deletion-title">Delete workspace?</h2>
            <p id="workspace-deletion-description">Epic permanently deletes this workspace and its stored data.</p>
            <div id="workspace-deletion-preview"></div>
            <p id="workspace-deletion-error" role="alert"></p>
            <div class="workspace-actions">
              <button id="workspace-deletion-cancel" type="button" autofocus>Cancel</button>
              <button id="workspace-deletion-confirm" type="button" class="workspace-destructive" disabled>Delete workspace</button>
            </div>
          </dialog>
        </section>
        """;

    /// <summary>
    /// Keeps the confirmation readable and its focus indicator visible.
    /// </summary>
    internal const string Styles = """
        #workspace-management { max-width: 46rem; margin-block: 1.5rem; }
        #workspace-management button { padding: .4rem .8rem; }
        #workspace-management button:focus-visible { outline: 2px solid currentColor; outline-offset: 3px; }
        #workspace-list { padding-inline-start: 1.5rem; }
        #workspace-list li { margin-block: .65rem; }
        #workspace-list button { margin-inline-start: .65rem; }
        #workspace-deletion { width: min(36rem, 85vw); max-height: 80vh; border: 1px solid; padding: 1.25rem; }
        #workspace-deletion::backdrop { background: rgb(0 0 0 / 55%); }
        #workspace-deletion-preview { overflow-wrap: anywhere; }
        .workspace-actions { display: flex; flex-wrap: wrap; gap: .75rem; justify-content: flex-end; }
        button.workspace-destructive:not(:disabled) { background: #991b1b; border: 1px solid #991b1b; color: white; }
        button.workspace-destructive:focus-visible { outline-color: #991b1b; }
        """;

    /// <summary>
    /// Ties approval to the open dialog and reconciles ambiguous responses by operation ID.
    /// </summary>
    internal const string Script = """
        const workspacePanel = document.querySelector('#workspace-management');
        const workspaceList = document.querySelector('#workspace-list');
        const workspaceStatus = document.querySelector('#workspace-status');
        const workspaceDialog = document.querySelector('#workspace-deletion');
        const deleteTitle = document.querySelector('#workspace-deletion-title');
        const deletePreview = document.querySelector('#workspace-deletion-preview');
        const deleteError = document.querySelector('#workspace-deletion-error');
        const cancelDelete = document.querySelector('#workspace-deletion-cancel');
        const confirmDelete = document.querySelector('#workspace-deletion-confirm');
        const workspaceNames = new Map();
        let workspaceHeaders;
        let workspaceCatalog;
        let catalogRequest = 0;
        let selection;
        let deleting = false;

        async function workspaceRequest(path, body) {
          const options = { headers: workspaceHeaders };
          if (body !== undefined) Object.assign(options, { method: 'POST', body: JSON.stringify(body) });
          const response = await fetch('/api/workspaces' + path, options);
          if (!response.ok) {
            const failure = await response.json().catch(() => undefined);
            const error = new Error(failure?.message || 'Epic could not process the workspace request.');
            error.status = response.status;
            error.code = failure?.code;
            error.writeOutcome = failure?.writeOutcome;
            throw error;
          }
          return response.json();
        }

        function resetWorkspaceManagement() {
          workspaceHeaders = undefined;
          ++catalogRequest;
          workspaceCatalog = undefined;
          selection = undefined;
          deleting = false;
          confirmDelete.disabled = true;
          confirmDelete.textContent = 'Delete workspace';
          cancelDelete.disabled = false;
          if (workspaceDialog.open) workspaceDialog.close();
          workspaceStatus.textContent = '';
          workspaceList.replaceChildren();
          workspaceNames.clear();
          workspacePanel.hidden = true;
        }

        async function loadWorkspaceManagement(headers) {
          workspaceHeaders = headers;
          const request = ++catalogRequest;
          try {
            const catalog = await workspaceRequest('');
            if (workspaceHeaders !== headers || catalogRequest !== request) return;
            renderWorkspaceList(catalog);
            workspacePanel.hidden = false;
          } catch (error) {
            if (workspaceHeaders !== headers || catalogRequest !== request) return;
            workspacePanel.hidden = true;
            if (![401, 403, 404].includes(error.status)) {
              document.querySelector('#status').textContent = error.message;
            }
          }
        }

        function renderWorkspaceList(catalog) {
          workspaceCatalog = catalog;
          const pending = new Map(catalog.pending.map(item => [item.workspaceId, item]));
          workspaceList.replaceChildren();
          for (const workspace of catalog.workspaces) {
            workspaceNames.set(workspace.id, workspace.name);
            if (pending.has(workspace.id)) continue;
            const row = document.createElement('li');
            row.textContent = workspace.name;
            if (catalog.canDelete) {
              const button = rowAction(row, 'Delete workspace', () => void previewWorkspaceDeletion(workspace));
              button.setAttribute('aria-label', 'Delete workspace ' + workspace.name);
            }
            workspaceList.append(row);
          }
          for (const operation of pending.values()) {
            const row = document.createElement('li');
            const name = workspaceNames.get(operation.workspaceId) || operation.workspaceId;
            row.textContent = name + (operation.committed ? ' - checkout cleanup pending' : ' - deletion in progress or awaiting recovery');
            rowAction(row, 'Retry recovery', () => void retryWorkspaceRecovery(operation));
            workspaceList.append(row);
          }
          if (workspaceList.childElementCount === 0) {
            const row = document.createElement('li');
            row.textContent = 'No workspaces are available.';
            workspaceList.append(row);
          }
        }

        function rowAction(row, label, action) {
          const button = document.createElement('button');
          button.type = 'button';
          button.textContent = label;
          button.addEventListener('click', action);
          row.append(button);
          return button;
        }

        async function previewWorkspaceDeletion(workspace) {
          const request = { workspace };
          selection = request;
          deleteTitle.textContent = 'Delete ' + workspace.name + '?';
          deleteError.textContent = '';
          deletePreview.textContent = 'Checking workspace data and managed checkouts...';
          confirmDelete.disabled = true;
          workspaceDialog.showModal();
          cancelDelete.focus();
          try {
            const preview = await workspaceRequest('/' + workspace.id + '/deletion/preview', {});
            if (selection !== request) return;
            deletePreview.replaceChildren();
            appendPreviewList('Epic records', Object.entries(preview.counts).map(([key, count]) => key.replace(/([a-z])([A-Z])/g, '$1 $2') + ': ' + count));
            appendPreviewList('Managed checkout folders', preview.managedPaths);
            appendPreviewList('Local Git work that will be lost', preview.localWork);
            if (preview.hasUncertainPublications) {
              appendPreviewList('Provider publication', ['A previous publication may still complete at its provider. Deletion removes the local receipt.']);
            }
            if (preview.blocker) deleteError.textContent = preview.blocker;
            request.receipt = preview.receipt;
            confirmDelete.disabled = !request.receipt;
          } catch (error) {
            if (selection === request) {
              deletePreview.replaceChildren();
              deleteError.textContent = error.message;
            }
          }
        }

        function appendPreviewList(heading, values) {
          if (values.length === 0) return;
          const title = document.createElement('h3');
          title.textContent = heading;
          const list = document.createElement('ul');
          for (const value of values) {
            const row = document.createElement('li');
            row.textContent = value;
            list.append(row);
          }
          deletePreview.append(title, list);
        }

        cancelDelete.addEventListener('click', () => workspaceDialog.close());
        workspaceDialog.addEventListener('cancel', event => { if (deleting) event.preventDefault(); });
        workspaceDialog.addEventListener('close', () => { if (!workspaceDialog.open) selection = undefined; });
        document.querySelector('#workspace-refresh').addEventListener('click', () => void refreshWorkspaceList());
        confirmDelete.addEventListener('click', async () => {
          if (deleting || !selection?.receipt) return;
          const request = selection;
          const { workspace, receipt } = request;
          const session = workspaceHeaders;
          const path = '/' + workspace.id + '/deletion';
          deleting = true;
          confirmDelete.disabled = true;
          cancelDelete.disabled = true;
          deleteError.textContent = '';
          confirmDelete.textContent = 'Deleting...';
          try {
            const outcome = await workspaceRequest(path, { receipt });
            if (workspaceHeaders === session) await showWorkspaceOutcome(workspace, outcome, request);
          } catch (error) {
            if (workspaceHeaders !== session) return;
            if (error.writeOutcome !== 'Rejected' && error.writeOutcome !== 'NotCommitted') {
              const outcome = await workspaceRequest(path + '/' + receipt).catch(() => undefined);
              if (workspaceHeaders !== session) return;
              if (outcome) {
                await showWorkspaceOutcome(workspace, outcome, request);
                return;
              }
            }
            deleteError.textContent = error.message;
            if (error.code === 'workspace-deletion-stale' || error.writeOutcome === 'NotCommitted') {
              request.receipt = undefined;
            }
          } finally {
            if (workspaceHeaders === session) {
              deleting = false;
              cancelDelete.disabled = false;
              confirmDelete.textContent = 'Delete workspace';
              confirmDelete.disabled = !request.receipt;
              if (workspaceDialog.open) cancelDelete.focus();
            }
          }
        });

        async function showWorkspaceOutcome(workspace, outcome, origin) {
          const session = workspaceHeaders;
          const ownsDialog = origin !== undefined && selection === origin && workspaceDialog.open;
          if (ownsDialog) workspaceDialog.close();
          // Any catalog read started before this outcome can still contain the deleted workspace.
          ++catalogRequest;
          if (workspaceCatalog && (outcome.committed || outcome.recoveryPending)) {
            const pending = workspaceCatalog.pending.filter(item => item.workspaceId !== workspace.id);
            if (outcome.cleanupPending || outcome.recoveryPending) pending.push(outcome);
            const workspaces = outcome.committed
              ? workspaceCatalog.workspaces.filter(item => item.id !== workspace.id)
              : workspaceCatalog.workspaces;
            renderWorkspaceList({ ...workspaceCatalog, workspaces, pending });
          }
          const message = outcome.committed
            ? outcome.cleanupPending
              ? workspace.name + ' was removed. ' + (outcome.cleanupError || 'Managed checkout cleanup is still pending.')
              : workspace.name + ' was deleted.'
            : outcome.recoveryPending
              ? 'Workspace recovery is pending.'
              : 'Epic restored the workspace. Preview it again before deleting it.';
          workspaceStatus.textContent = message;
          const refreshed = await refreshWorkspaceList(true);
          if (workspaceHeaders !== session) return;
          if (refreshed === false && workspaceStatus.textContent === message) {
            workspaceStatus.textContent = message + ' Refresh workspaces to reload the list.';
          }
          if (ownsDialog && !workspaceDialog.open) focusWorkspaceList();
        }

        async function refreshWorkspaceList(preserveStatus = false) {
          const session = workspaceHeaders;
          const request = ++catalogRequest;
          try {
            const catalog = await workspaceRequest('');
            if (workspaceHeaders !== session || catalogRequest !== request) return;
            renderWorkspaceList(catalog);
            return true;
          } catch (error) {
            if (workspaceHeaders !== session || catalogRequest !== request) return;
            if (!preserveStatus) workspaceStatus.textContent = error.message;
            return false;
          }
        }

        async function retryWorkspaceRecovery(operation) {
          const session = workspaceHeaders;
          const path = '/' + operation.workspaceId + '/deletion';
          try {
            const outcome = await workspaceRequest(path, { operationId: operation.operationId });
            if (workspaceHeaders === session) {
              await showWorkspaceOutcome({ id: operation.workspaceId, name: workspaceNames.get(operation.workspaceId) || 'The workspace' }, outcome);
            }
          } catch (error) {
            if (workspaceHeaders !== session) return;
            workspaceStatus.textContent = error.message;
            await refreshWorkspaceList(true);
          }
        }

        function focusWorkspaceList() {
          (workspaceList.querySelector('button') || document.querySelector('#workspaces-heading')).focus();
        }
        """;
}
