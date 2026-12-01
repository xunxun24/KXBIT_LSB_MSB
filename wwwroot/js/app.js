document.addEventListener('DOMContentLoaded', () => {
    if (window.location.protocol === 'file:') {
        alert('⚠️ Important: You opened index.html directly from your folder.\n\nThe backend server runs at: http://localhost:5000\n\nPlease open http://localhost:5000 in your browser!');
    }

    // Global State
    const state = {
        currentUser: null,
        token: localStorage.getItem('karls_auth_token') || '',

        // Image Studio State
        embedFile: null,
        embedImageObj: null,
        embedOverlayImage: null,
        embedIsVideo: false,
        embedLogoFile: null,
        embedRoi: { x: 0, y: 0, w: 0, h: 0 },
        embedAvailableCapacity: 0,
        embedRoiCoverage: 100,
        isDrawingRoi: false,
        dragStart: { x: 0, y: 0 },
        lastStegoBlob: null,
        lastStegoFileName: '',
        extractFile: null,
        compareOrigFile: null,
        compareStegoFile: null,

        // Video Studio State
        vdrmFile: null,
        vdrmLogoFile: null,
        vdrmLastResultBlob: null,
        vdrmLastResultName: '',
        tierFile: null,
        tierLastResultBlob: null,
        tierLastResultName: '',
        vinvFile: null,
        vinvLastExtractedLogoBlob: null,
        currentPortalFilter: 'ALL'
    };

    // Auto-detect downloader machine network IP and Motherboard UUID
    async function initNetworkInfo() {
        try {
            const res = await fetch('/api/videoid/client-network-info');
            if (res.ok) {
                const data = await res.json();
                if (data.ip) {
                    state.currentIp = data.ip;
                    const ipInput = document.getElementById('vdrm-client-ip');
                    if (ipInput && !state.hasCustomIp) ipInput.value = data.ip;
                }
                if (data.deviceFingerprint) {
                    state.currentDeviceFp = data.deviceFingerprint;
                    state.currentMachineName = data.machineName;
                    const devInput = document.getElementById('vdrm-device-uuid-input');
                    if (devInput && !state.hasCustomDevFp) devInput.value = data.deviceFingerprint;
                }
            }
        } catch { }
    }
    initNetworkInfo();

    document.getElementById('btn-vdrm-use-local-device')?.addEventListener('click', () => {
        const devInput = document.getElementById('vdrm-device-uuid-input');
        const ipInput = document.getElementById('vdrm-client-ip');
        const note = document.getElementById('vdrm-device-sim-note');
        if (devInput && state.currentDeviceFp) devInput.value = state.currentDeviceFp;
        if (ipInput && state.currentIp) ipInput.value = state.currentIp;
        if (note) {
            note.textContent = 'Using Current Workstation Dell Hardware UUID';
            note.style.color = 'var(--accent-green)';
        }
        showToast('Set to Current Laptop (Dell Workstation)', 'info');
    });

    document.getElementById('btn-vdrm-sim-device-a')?.addEventListener('click', () => {
        const devInput = document.getElementById('vdrm-device-uuid-input');
        const ipInput = document.getElementById('vdrm-client-ip');
        const note = document.getElementById('vdrm-device-sim-note');
        if (devInput) devInput.value = '8A7B6C5D-1122-3344-5566-778899AABBCC';
        if (ipInput) ipInput.value = '10.88.24.15';
        if (note) {
            note.textContent = 'Simulating External Recipient Device A (Leak source)';
            note.style.color = '#facc15';
        }
        showToast('Simulating Recipient Device A (IP: 10.88.24.15, UUID: 8A7B6C5D-...)', 'info');
    });

    // ==================== Theme Toggle ====================
    const themeToggleBtn = document.getElementById('btn-theme-toggle');
    const savedTheme = localStorage.getItem('karls_theme') || 'dark';

    function applyTheme(theme) {
        if (theme === 'light') {
            document.documentElement.setAttribute('data-theme', 'light');
            if (themeToggleBtn) themeToggleBtn.textContent = '☀️ Light';
        } else {
            document.documentElement.removeAttribute('data-theme');
            if (themeToggleBtn) themeToggleBtn.textContent = '🌙 Dark';
        }
        localStorage.setItem('karls_theme', theme);
    }
    applyTheme(savedTheme);

    themeToggleBtn?.addEventListener('click', () => {
        const currentTheme = document.documentElement.getAttribute('data-theme') === 'light' ? 'light' : 'dark';
        const nextTheme = currentTheme === 'light' ? 'dark' : 'light';
        applyTheme(nextTheme);
        showToast(`Switched to ${nextTheme === 'dark' ? 'Dark' : 'Light'} Mode`, 'info');
    });

    // ==================== Studio Switcher Navigation ====================
    const btnStudioImage = document.getElementById('btn-studio-image');
    const btnStudioVideo = document.getElementById('btn-studio-video');
    const imageStudioContainer = document.getElementById('image-studio-container');
    const videoStudioContainer = document.getElementById('video-studio-container');

    btnStudioImage?.addEventListener('click', () => {
        btnStudioImage.classList.add('active');
        btnStudioVideo?.classList.remove('active');
        imageStudioContainer.style.display = 'block';
        videoStudioContainer.style.display = 'none';
    });

    btnStudioVideo?.addEventListener('click', () => {
        btnStudioVideo.classList.add('active');
        btnStudioImage?.classList.remove('active');
        imageStudioContainer.style.display = 'none';
        videoStudioContainer.style.display = 'block';
        // Auto select Embed Secret (Video) if no video tab is active
        const activeVTab = document.querySelector('[data-vtab].active') || document.querySelector('[data-vtab="vtab-embed-video"]');
        if (activeVTab) {
            activeVTab.click();
        }
    });

    // ==================== Image Studio Sub-Tabs ====================
    const navTabs = document.querySelectorAll('#image-studio-container .nav-tab[data-tab]');
    const tabContents = document.querySelectorAll('#image-studio-container .tab-content');

    navTabs.forEach(tab => {
        tab.addEventListener('click', () => {
            const target = tab.dataset.tab;
            if (!target) return;
            navTabs.forEach(t => t.classList.remove('active'));
            tabContents.forEach(c => c.classList.remove('active'));

            tab.classList.add('active');
            document.getElementById(target)?.classList.add('active');
        });
    });

    // Quick direct jump buttons from Image Studio to Video Steganography Studio
    document.querySelectorAll('#nav-btn-goto-video-embed, #btn-quick-goto-video-embed').forEach(btn => {
        btn?.addEventListener('click', () => {
            btnStudioVideo?.click();
            switchVideoTab('vtab-embed-video');
        });
    });

    document.getElementById('btn-quick-goto-video-extract')?.addEventListener('click', () => {
        btnStudioVideo?.click();
        switchVideoTab('vtab-extract-video');
    });

    document.getElementById('btn-quick-goto-image-extract')?.addEventListener('click', () => {
        btnStudioImage?.click();
        switchImageTab('tab-extract');
    });

    function switchImageTab(tabId) {
        const btn = document.querySelector(`.nav-tab[data-tab="${tabId}"]`);
        if (btn) btn.click();
    }

    // ==================== Video Studio Sub-Tabs ====================
    const vnavTabs = document.querySelectorAll('[data-vtab]');
    const vtabContents = document.querySelectorAll('.vtab-content');

    vnavTabs.forEach(tab => {
        tab.addEventListener('click', () => {
            const target = tab.dataset.vtab;
            vnavTabs.forEach(t => t.classList.remove('active'));
            vtabContents.forEach(c => c.classList.remove('active'));

            tab.classList.add('active');
            document.getElementById(target)?.classList.add('active');
        });
    });

    function switchVideoTab(vtabId) {
        const btn = document.querySelector(`[data-vtab="${vtabId}"]`);
        if (btn) btn.click();
    }

    // ==================== Authentication & Session ====================
    const authModal = document.getElementById('auth-modal');
    const btnAuthModalOpen = document.getElementById('btn-auth-modal-open');
    const btnCloseAuthModal = document.getElementById('btn-close-auth-modal');
    const tabBtnSignin = document.getElementById('tab-btn-signin');
    const tabBtnSignup = document.getElementById('tab-btn-signup');
    const formSignin = document.getElementById('form-signin');
    const formSignup = document.getElementById('form-signup');
    const authDisplayName = document.getElementById('auth-display-name');
    const authDisplayRole = document.getElementById('auth-display-role');
    const btnLogout = document.getElementById('btn-logout');

    function openAuthModal(tab = 'signin') {
        if (!authModal) return;
        authModal.style.display = 'flex';

        // Update active user status box if logged in
        const activeInfo = document.getElementById('modal-active-user-info');
        const activeBadge = document.getElementById('modal-active-user-badge');
        const activeName = document.getElementById('modal-active-user-name');
        if (state.currentUser) {
            if (activeInfo) activeInfo.style.display = 'block';
            if (activeBadge) activeBadge.textContent = state.currentUser.role;
            if (activeName) activeName.textContent = `${state.currentUser.username} (${state.currentUser.email || 'ID: ' + state.currentUser.userId})`;
        } else {
            if (activeInfo) activeInfo.style.display = 'none';
        }

        if (tab === 'signup') {
            tabBtnSignup?.click();
        } else {
            tabBtnSignin?.click();
        }
    }

    btnAuthModalOpen?.addEventListener('click', () => {
        openAuthModal(state.currentUser ? 'signin' : 'signin');
    });

    // Step 2 Direct "➕ Register Account" button trigger
    document.getElementById('btn-open-create-account-modal')?.addEventListener('click', () => {
        openAuthModal('signup');
    });

    btnCloseAuthModal?.addEventListener('click', () => {
        authModal.style.display = 'none';
    });

    // Close modal on background click
    authModal?.addEventListener('click', (e) => {
        if (e.target === authModal) {
            authModal.style.display = 'none';
        }
    });

    // Password visibility toggles
    document.querySelectorAll('.btn-toggle-pwd').forEach(btn => {
        btn.addEventListener('click', () => {
            const targetId = btn.dataset.target;
            const input = document.getElementById(targetId);
            if (input) {
                if (input.type === 'password') {
                    input.type = 'text';
                    btn.textContent = '🙈';
                } else {
                    input.type = 'password';
                    btn.textContent = '👁️';
                }
            }
        });
    });

    tabBtnSignin?.addEventListener('click', () => {
        tabBtnSignin.classList.add('active');
        tabBtnSignup?.classList.remove('active');
        formSignin.style.display = 'block';
        formSignup.style.display = 'none';
        const title = document.getElementById('modal-auth-title');
        if (title) title.textContent = 'Account Sign In';
        const sErr = document.getElementById('signin-error-box');
        if (sErr) sErr.style.display = 'none';
    });

    tabBtnSignup?.addEventListener('click', () => {
        tabBtnSignup.classList.add('active');
        tabBtnSignin?.classList.remove('active');
        formSignin.style.display = 'none';
        formSignup.style.display = 'block';
        const title = document.getElementById('modal-auth-title');
        if (title) title.textContent = 'Create New Account';
        const rErr = document.getElementById('signup-error-box');
        if (rErr) rErr.style.display = 'none';

        // If an Admin/Distributor is currently logged in, uncheck auto-login by default so they don't lose distribution rights
        const autoLoginChk = document.getElementById('signup-auto-login');
        if (autoLoginChk) {
            autoLoginChk.checked = !state.currentUser || (state.currentUser.role !== 'Admin' && state.currentUser.role !== 'Distributor');
        }
    });

    // 1-Click Demo Credentials
    document.querySelectorAll('.btn-demo-auth').forEach(btn => {
        btn.addEventListener('click', () => {
            const email = btn.dataset.email;
            const pass = btn.dataset.pass;
            document.getElementById('signin-email').value = email;
            document.getElementById('signin-password').value = pass;
            formSignin.dispatchEvent(new Event('submit'));
        });
    });

    formSignin?.addEventListener('submit', async (e) => {
        e.preventDefault();
        const email = document.getElementById('signin-email').value.trim();
        const password = document.getElementById('signin-password').value;
        const errBox = document.getElementById('signin-error-box');
        const submitBtn = document.getElementById('btn-submit-signin');

        if (errBox) errBox.style.display = 'none';
        if (submitBtn) {
            submitBtn.disabled = true;
            submitBtn.textContent = '⏳ Signing in...';
        }

        try {
            const res = await fetch('/api/auth/login', {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ emailOrUsername: email, password: password })
            });
            const data = await res.json();
            if (data.success) {
                state.currentUser = data;
                state.token = data.token;
                localStorage.setItem('karls_auth_token', data.token);
                updateAuthUI();
                authModal.style.display = 'none';
                showToast(`Welcome back, ${data.username}! (${data.role})`, 'success');
                if (typeof loadRegisteredRecipients === 'function') {
                    loadRegisteredRecipients();
                }
            } else {
                const msg = data.errorMessage || 'Login failed. Check your credentials.';
                if (errBox) {
                    errBox.textContent = msg;
                    errBox.style.display = 'block';
                }
                showToast(msg, 'error');
            }
        } catch (err) {
            const msg = 'Authentication network error: ' + err.message;
            if (errBox) {
                errBox.textContent = msg;
                errBox.style.display = 'block';
            }
            showToast(msg, 'error');
        } finally {
            if (submitBtn) {
                submitBtn.disabled = false;
                submitBtn.textContent = 'Sign In to Platform';
            }
        }
    });

    formSignup?.addEventListener('submit', async (e) => {
        e.preventDefault();
        const username = document.getElementById('signup-name').value.trim();
        const email = document.getElementById('signup-email').value.trim();
        const password = document.getElementById('signup-password').value;
        const role = document.getElementById('signup-role').value;
        const department = document.getElementById('signup-department').value.trim();
        const autoLogin = document.getElementById('signup-auto-login')?.checked ?? true;
        const errBox = document.getElementById('signup-error-box');
        const submitBtn = document.getElementById('btn-submit-signup');

        if (errBox) errBox.style.display = 'none';

        if (!username) {
            showToast('Username is required.', 'error');
            return;
        }
        if (!email || !email.includes('@')) {
            const msg = 'Please enter a valid email address (e.g. user@company.com).';
            if (errBox) { errBox.textContent = msg; errBox.style.display = 'block'; }
            showToast(msg, 'error');
            return;
        }
        if (!password || password.length < 6) {
            const msg = 'Password must be at least 6 characters.';
            if (errBox) { errBox.textContent = msg; errBox.style.display = 'block'; }
            showToast(msg, 'error');
            return;
        }

        if (submitBtn) {
            submitBtn.disabled = true;
            submitBtn.textContent = '⏳ Creating Account...';
        }

        try {
            const res = await fetch('/api/auth/register', {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ username, email, password, role, department })
            });
            const data = await res.json();
            if (data.success) {
                if (autoLogin) {
                    state.currentUser = data;
                    state.token = data.token;
                    localStorage.setItem('karls_auth_token', data.token);
                    updateAuthUI();
                }

                authModal.style.display = 'none';
                formSignup.reset();
                showToast(`✅ Account "${data.username}" (${data.role} - ID: ${data.userId}) created successfully!`, 'success');

                // Immediately reload recipient table so the newly created account appears right away!
                if (typeof loadRegisteredRecipients === 'function') {
                    await loadRegisteredRecipients();
                }
            } else {
                const msg = data.errorMessage || 'Registration failed.';
                if (errBox) {
                    errBox.textContent = msg;
                    errBox.style.display = 'block';
                }
                showToast(msg, 'error');
            }
        } catch (err) {
            const msg = 'Registration network error: ' + err.message;
            if (errBox) {
                errBox.textContent = msg;
                errBox.style.display = 'block';
            }
            showToast(msg, 'error');
        } finally {
            if (submitBtn) {
                submitBtn.disabled = false;
                submitBtn.textContent = 'Register Account';
            }
        }
    });

    btnLogout?.addEventListener('click', async () => {
        if (state.token) {
            try {
                await fetch('/api/auth/logout', {
                    method: 'POST',
                    headers: { 'Authorization': `Bearer ${state.token}` }
                });
            } catch { }
        }
        state.currentUser = null;
        state.token = '';
        localStorage.removeItem('karls_auth_token');
        updateAuthUI();
        showToast('You have signed out.', 'info');
    });

    function updateAuthUI() {
        if (state.currentUser) {
            authDisplayName.textContent = state.currentUser.username;
            authDisplayRole.textContent = state.currentUser.role;
            authDisplayRole.style.display = 'inline-block';
            btnLogout.style.display = 'inline-block';
        } else {
            authDisplayName.textContent = 'Sign In';
            authDisplayRole.style.display = 'none';
            btnLogout.style.display = 'none';
        }

        const isAdmin = state.currentUser && state.currentUser.role === 'Admin';
        const btnAdminManager = document.getElementById('btn-open-admin-user-manager');
        const thAdminActions = document.getElementById('th-admin-actions');
        const btnHeaderAdmin = document.getElementById('btn-header-admin-manage');

        // Always show the admin manager buttons so users and evaluators can immediately discover the entrance
        if (btnAdminManager) btnAdminManager.style.display = 'inline-flex';
        if (thAdminActions) thAdminActions.style.display = '';
        if (btnHeaderAdmin) btnHeaderAdmin.style.display = 'inline-flex';

        if (typeof renderRecipientsTable === 'function' && typeof loadedUsersList !== 'undefined' && loadedUsersList && loadedUsersList.length > 0) {
            renderRecipientsTable(loadedUsersList);
        }
    }

    // Auto check session on load
    async function restoreSession() {
        if (!state.token) {
            return;
        }
        try {
            const res = await fetch('/api/auth/me', {
                headers: { 'Authorization': `Bearer ${state.token}` }
            });
            const data = await res.json();
            if (data.success) {
                state.currentUser = data;
                updateAuthUI();
            } else {
                state.token = '';
                localStorage.removeItem('karls_auth_token');
            }
        } catch {
        }
    }
    restoreSession();

    // ==================== IMAGE STUDIO LOGIC ====================
    const embedDropzone = document.getElementById('embed-dropzone');
    const embedFileInput = document.getElementById('embed-file-input');
    const embedFileInfo = document.getElementById('embed-file-info');
    const embedFilename = document.getElementById('embed-filename');
    const embedFilesize = document.getElementById('embed-filesize');
    const embedCanvas = document.getElementById('embed-canvas');
    const embedPlaceholder = document.getElementById('embed-placeholder');
    const ctx = embedCanvas.getContext('2d');

    const roiRadios = document.querySelectorAll('input[name="embed-roi-mode"]');
    const manualRoiControls = document.getElementById('manual-roi-controls');
    const aiRoiControls = document.getElementById('ai-roi-controls');
    const roiX = document.getElementById('roi-x');
    const roiY = document.getElementById('roi-y');
    const roiW = document.getElementById('roi-w');
    const roiH = document.getElementById('roi-h');

    const btnToggleEmbedPwd = document.getElementById('btn-toggle-embed-pwd');
    const embedPasswordInput = document.getElementById('embed-password');
    const btnExecuteEmbed = document.getElementById('btn-execute-embed');
    const embedSuccessCard = document.getElementById('embed-success-card');
    const resultFilename = document.getElementById('result-filename');
    const btnDownloadStego = document.getElementById('btn-download-stego');
    const btnSendToExtractor = document.getElementById('btn-send-to-extractor');
    const btnSendToComparator = document.getElementById('btn-send-to-comparator');

    // Secret Logo Elements
    const btnSelectLogo = document.getElementById('btn-select-logo');
    const btnClearLogo = document.getElementById('btn-clear-logo');
    const embedLogoFileInput = document.getElementById('embed-logo-input');
    const logoPreviewBox = document.getElementById('logo-preview-box');
    const embedLogoThumb = document.getElementById('embed-logo-thumb');
    const embedLogoName = document.getElementById('embed-logo-name');
    const logoFileStatus = document.getElementById('logo-file-status');

    btnSelectLogo?.addEventListener('click', () => embedLogoFileInput.click());

    embedLogoFileInput?.addEventListener('change', () => {
        if (embedLogoFileInput.files.length) {
            const rawFile = embedLogoFileInput.files[0];
            logoFileStatus.textContent = 'Analyzing HD logo...';

            const img = new Image();
            img.onload = () => {
                const w = img.naturalWidth || img.width;
                const h = img.naturalHeight || img.height;
                const sizeKb = (rawFile.size / 1024).toFixed(2);

                // Preserve 100% original raw HD logo file
                state.embedLogoFile = rawFile;
                state.embedLogoWidth = w;
                state.embedLogoHeight = h;

                logoFileStatus.textContent = `${sizeKb} KB (${w}×${h}px - HD Original)`;
                embedLogoThumb.src = URL.createObjectURL(rawFile);
                embedLogoName.textContent = `${rawFile.name} (${w}×${h}px)`;
                logoPreviewBox.style.display = 'flex';
                btnClearLogo.style.display = 'inline-block';
                updateCapacityBudget();
                showToast(`Secret Logo '${rawFile.name}' loaded at full HD resolution (${w}×${h}px, ${sizeKb} KB)`, 'success');
            };
            img.onerror = () => {
                state.embedLogoFile = rawFile;
                logoFileStatus.textContent = `${(rawFile.size / 1024).toFixed(2)} KB`;
                updateCapacityBudget();
            };
            img.src = URL.createObjectURL(rawFile);
        }
    });

    btnClearLogo?.addEventListener('click', () => {
        state.embedLogoFile = null;
        embedLogoFileInput.value = '';
        logoPreviewBox.style.display = 'none';
        btnClearLogo.style.display = 'none';
        logoFileStatus.textContent = 'No logo';
        updateCapacityBudget();
        showToast('Secret Logo removed.', 'info');
    });

    // Embed Message Character Counter & Budget Update
    const embedMessageInput = document.getElementById('embed-message');
    const messageCharCount = document.getElementById('message-char-count');
    embedMessageInput.addEventListener('input', () => {
        messageCharCount.textContent = embedMessageInput.value.length;
        updateCapacityBudget();
    });

    // Universal Password Visibility Toggle for all password fields on the page
    document.querySelectorAll('.input-with-icon').forEach(wrapper => {
        const input = wrapper.querySelector('input');
        const toggleBtn = wrapper.querySelector('.icon-btn');
        if (input && toggleBtn) {
            toggleBtn.addEventListener('click', (e) => {
                e.preventDefault();
                e.stopPropagation();
                const isPass = input.type === 'password';
                input.type = isPass ? 'text' : 'password';
                toggleBtn.textContent = isPass ? '🔒' : '👁️';
                toggleBtn.title = isPass ? 'Hide password' : 'Show password';
                input.focus();
            });
        }
    });

    embedPasswordInput?.addEventListener('input', () => {
        updateCapacityBudget();
    });

    embedDropzone.addEventListener('click', () => embedFileInput.click());
    embedDropzone.addEventListener('dragover', (e) => { e.preventDefault(); embedDropzone.classList.add('dragover'); });
    embedDropzone.addEventListener('dragleave', () => embedDropzone.classList.remove('dragover'));
    embedDropzone.addEventListener('drop', (e) => {
        e.preventDefault();
        embedDropzone.classList.remove('dragover');
        if (e.dataTransfer.files.length) handleEmbedFile(e.dataTransfer.files[0]);
    });
    embedFileInput.addEventListener('change', () => {
        if (embedFileInput.files.length) handleEmbedFile(embedFileInput.files[0]);
    });

    function handleEmbedFile(file) {
        state.embedFile = file;
        state.embedIsVideo = file.type.startsWith('video/') || file.name.endsWith('.mp4') || file.name.endsWith('.avi');
        embedFilename.textContent = file.name;
        embedFilesize.textContent = formatBytes(file.size);
        embedFileInfo.style.display = 'flex';

        if (state.embedIsVideo) {
            embedPlaceholder.style.display = 'flex';
            embedCanvas.style.display = 'none';
            embedPlaceholder.innerHTML = `<svg width="54" height="54" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.2"><polygon points="23 7 16 12 23 17 23 7"/><rect x="1" y="5" width="15" height="14" rx="2" ry="2"/></svg><p>Video Loaded: ${file.name}</p>`;
        } else {
            const img = new Image();
            img.onload = () => {
                state.embedImageObj = img;
                state.embedOverlayImage = null;
                embedCanvas.width = img.naturalWidth || img.width;
                embedCanvas.height = img.naturalHeight || img.height;
                state.embedRoi = { x: 0, y: 0, w: embedCanvas.width, h: embedCanvas.height };
                state.embedAvailableCapacity = Math.floor((embedCanvas.width * embedCanvas.height * 3) / 8);
                state.embedRoiCoverage = 100;
                redrawEmbedCanvas();
                embedPlaceholder.style.display = 'none';
                embedCanvas.style.display = 'block';
                updateCapacityBudget();
                requestCapacityCheck();
            };
            img.src = URL.createObjectURL(file);
        }
    }

    roiRadios.forEach(radio => {
        radio.addEventListener('change', () => {
            const mode = radio.value;
            manualRoiControls.style.display = mode === 'manual' ? 'block' : 'none';
            aiRoiControls.style.display = mode === 'ai' ? 'block' : 'none';
            const cannyControls = document.getElementById('canny-roi-controls');
            if (cannyControls) cannyControls.style.display = mode === 'grayscale' ? 'block' : 'none';

            const cannyStagesSection = document.getElementById('canny-stages-section');
            if (cannyStagesSection) cannyStagesSection.style.display = mode === 'grayscale' ? 'block' : 'none';

            if (mode === 'full' && state.embedImageObj) {
                state.embedRoi = { x: 0, y: 0, w: embedCanvas.width, h: embedCanvas.height };
                state.embedOverlayImage = null;
                state.embedAvailableCapacity = Math.floor((embedCanvas.width * embedCanvas.height * 3) / 8);
                state.embedRoiCoverage = 100;
                redrawEmbedCanvas();
                updateCapacityBudget();
                requestCapacityCheck();
            } else if (mode === 'ai' && state.embedFile) {
                btnRunAiRoi.click();
            } else if (mode === 'grayscale' && state.embedFile) {
                document.getElementById('btn-run-canny-roi')?.click();
            }
        });
    });

    function redrawEmbedCanvas() {
        if (!state.embedImageObj) return;
        ctx.clearRect(0, 0, embedCanvas.width, embedCanvas.height);
        ctx.drawImage(state.embedImageObj, 0, 0);

        if (state.embedOverlayImage) {
            ctx.drawImage(state.embedOverlayImage, 0, 0);
        }

        const activeMode = document.querySelector('input[name="embed-roi-mode"]:checked').value;
        if (activeMode === 'manual' && state.embedRoi.w > 0 && state.embedRoi.h > 0) {
            ctx.strokeStyle = '#00ffe6';
            ctx.lineWidth = 3;
            ctx.strokeRect(state.embedRoi.x, state.embedRoi.y, state.embedRoi.w, state.embedRoi.h);

            ctx.fillStyle = 'rgba(0, 255, 230, 0.2)';
            ctx.fillRect(state.embedRoi.x, state.embedRoi.y, state.embedRoi.w, state.embedRoi.h);
        }
    }

    // Manual Drawing on Canvas
    embedCanvas.addEventListener('mousedown', (e) => {
        const activeMode = document.querySelector('input[name="embed-roi-mode"]:checked').value;
        if (activeMode !== 'manual') return;

        const rect = embedCanvas.getBoundingClientRect();
        const scaleX = embedCanvas.width / rect.width;
        const scaleY = embedCanvas.height / rect.height;

        state.isDrawingRoi = true;
        state.dragStart = {
            x: Math.round((e.clientX - rect.left) * scaleX),
            y: Math.round((e.clientY - rect.top) * scaleY)
        };
        state.embedOverlayImage = null;
    });

    embedCanvas.addEventListener('mousemove', (e) => {
        if (!state.isDrawingRoi) return;
        const rect = embedCanvas.getBoundingClientRect();
        const scaleX = embedCanvas.width / rect.width;
        const scaleY = embedCanvas.height / rect.height;

        const curX = Math.round((e.clientX - rect.left) * scaleX);
        const curY = Math.round((e.clientY - rect.top) * scaleY);

        const x = Math.min(state.dragStart.x, curX);
        const y = Math.min(state.dragStart.y, curY);
        const w = Math.abs(curX - state.dragStart.x);
        const h = Math.abs(curY - state.dragStart.y);

        state.embedRoi = { x, y, w, h };
        roiX.value = x;
        roiY.value = y;
        roiW.value = w;
        roiH.value = h;

        // Calculate live estimated capacity while dragging
        state.embedAvailableCapacity = Math.floor((w * h * 3) / 8);
        if (embedCanvas.width > 0 && embedCanvas.height > 0) {
            state.embedRoiCoverage = Math.round(((w * h) / (embedCanvas.width * embedCanvas.height)) * 10000) / 100;
        }

        redrawEmbedCanvas();
        updateCapacityBudget();
    });

    embedCanvas.addEventListener('mouseup', () => {
        if (state.isDrawingRoi) {
            state.isDrawingRoi = false;
            requestCapacityCheck();
        }
    });

    [roiX, roiY, roiW, roiH].forEach(input => {
        input?.addEventListener('input', () => {
            const x = parseInt(roiX.value, 10) || 0;
            const y = parseInt(roiY.value, 10) || 0;
            const w = parseInt(roiW.value, 10) || 0;
            const h = parseInt(roiH.value, 10) || 0;
            state.embedRoi = { x, y, w, h };
            state.embedAvailableCapacity = Math.floor((w * h * 3) / 8);
            if (embedCanvas.width > 0 && embedCanvas.height > 0) {
                state.embedRoiCoverage = Math.round(((w * h) / (embedCanvas.width * embedCanvas.height)) * 10000) / 100;
            }
            redrawEmbedCanvas();
            updateCapacityBudget();
        });
        input?.addEventListener('change', () => {
            requestCapacityCheck();
        });
    });

    // AI Human Detection Button
    const btnRunAiRoi = document.getElementById('btn-run-ai-roi');
    const aiRoiStatus = document.getElementById('ai-roi-status');

    btnRunAiRoi?.addEventListener('click', async () => {
        if (!state.embedFile) {
            showToast('Please upload an image first.', 'error');
            return;
        }

        btnRunAiRoi.disabled = true;
        aiRoiStatus.textContent = 'Detecting human subject...';

        const formData = new FormData();
        formData.append('file', state.embedFile);

        try {
            const res = await fetch('/api/stego/detect-roi', {
                method: 'POST',
                body: formData
            });
            const data = await res.json();
            if (data.success) {
                if (data.roiWidth > 0 && data.roiHeight > 0) {
                    state.embedRoi = { x: data.roiX, y: data.roiY, w: data.roiWidth, h: data.roiHeight };
                }
                const overlay = new Image();
                overlay.onload = () => {
                    state.embedOverlayImage = overlay;
                    redrawEmbedCanvas();
                    aiRoiStatus.textContent = `ROI: ${data.roiCoveragePercent}% detected`;
                    document.getElementById('stat-roi-coverage').textContent = `${data.roiCoveragePercent}%`;
                    state.embedRoiCoverage = data.roiCoveragePercent;
                    showToast('AI Human detection completed successfully!', 'success');
                    requestCapacityCheck();
                };
                overlay.src = data.previewOverlayBase64;
            } else {
                aiRoiStatus.textContent = 'AI Detection Error';
                showToast(data.errorMessage || 'AI detection failed.', 'error');
            }
        } catch (e) {
            aiRoiStatus.textContent = 'Error';
            showToast('Failed to run AI detection: ' + e.message, 'error');
        } finally {
            btnRunAiRoi.disabled = false;
        }
    });

    // Grayscale Canny Detection Button (OpenCV Standard Benchmark)
    const btnRunCannyRoi = document.getElementById('btn-run-canny-roi');
    const cannyRoiStatus = document.getElementById('canny-roi-status');

    function renderCannyPipelineStages(data) {
        const cannyStagesSection = document.getElementById('canny-stages-section');
        if (cannyStagesSection) cannyStagesSection.style.display = 'block';

        if (!data.stages || !data.stages.length) return;

        state.cannyStagesData = data.stages;
        state.cannyFinalOverlayBase64 = data.previewOverlayBase64;

        // 1. Populate the 4 stage thumbnail images
        data.stages.forEach((stage, idx) => {
            const stepNum = idx + 1;
            const imgEl = document.getElementById(`canny-stage-img-${stepNum}`);
            const loadingEl = document.getElementById(`canny-stage-loading-${stepNum}`);
            if (imgEl && stage.imageBase64) {
                imgEl.src = stage.imageBase64;
                imgEl.style.display = 'block';
                if (loadingEl) loadingEl.style.display = 'none';
            }
        });

        const cards = document.querySelectorAll('.canny-stage-card');
        const detailText = document.getElementById('canny-stage-detail-text');

        function setActiveCard(stepNum) {
            cards.forEach(c => {
                const s = parseInt(c.dataset.stage);
                if (s === stepNum) {
                    c.style.borderColor = '#00ffe6';
                    c.style.boxShadow = '0 0 12px rgba(0,255,230,0.4)';
                    c.style.background = 'rgba(0,255,230,0.08)';
                } else {
                    c.style.borderColor = 'var(--border-color)';
                    c.style.boxShadow = 'none';
                    c.style.background = 'rgba(255,255,255,0.03)';
                }
            });
        }

        // 2. Pre-load stage images for smooth sequential canvas progression
        const stageImages = [];
        let loadedCount = 0;

        data.stages.forEach((stg, i) => {
            const img = new Image();
            img.onload = () => {
                loadedCount++;
                if (loadedCount === data.stages.length) {
                    runSequentialPreview();
                }
            };
            img.src = stg.imageBase64;
            stageImages[i] = img;
        });

        function runSequentialPreview() {
            let currentStage = 0;
            const intervalTime = 380; // ~380ms per stage for clear visibility
            const stageInterval = setInterval(() => {
                if (currentStage < data.stages.length) {
                    const stg = data.stages[currentStage];
                    setActiveCard(currentStage + 1);
                    if (detailText) {
                        detailText.innerHTML = `<strong>Step ${currentStage + 1}/4: ${stg.title}</strong> — ${stg.desc}`;
                    }

                    // Render stage image on the main canvas
                    if (stageImages[currentStage] && embedCanvas) {
                        embedPlaceholder.style.display = 'none';
                        embedCanvas.style.display = 'block';
                        ctx.clearRect(0, 0, embedCanvas.width, embedCanvas.height);
                        ctx.drawImage(stageImages[currentStage], 0, 0, embedCanvas.width, embedCanvas.height);
                    }

                    currentStage++;
                } else {
                    clearInterval(stageInterval);
                    // 3. Finally, reveal the detected ROI result on canvas!
                    displayFinalCannyRoi();
                }
            }, intervalTime);
        }

        function displayFinalCannyRoi() {
            setActiveCard(0);
            if (detailText) {
                detailText.innerHTML = `🎯 <strong>Final Detected ROI Result:</strong> OpenCV Canny edges dilated into 3px stego corridors (${data.roiCoveragePercent}% coverage).`;
            }

            const overlay = new Image();
            overlay.onload = () => {
                state.embedOverlayImage = overlay;
                redrawEmbedCanvas();
                if (cannyRoiStatus) cannyRoiStatus.textContent = `Edges: ${data.roiCoveragePercent}% detected (OpenCV)`;
                document.getElementById('stat-roi-coverage').textContent = `${data.roiCoveragePercent}%`;
                state.embedRoiCoverage = data.roiCoveragePercent;
                showToast(`OpenCV 4-Stage Pipeline completed! ROI Coverage: ${data.roiCoveragePercent}%`, 'success');
                requestCapacityCheck();
            };
            overlay.src = data.previewOverlayBase64;
        }

        // Attach click inspection handlers to each stage card
        cards.forEach(card => {
            card.onclick = () => {
                const stageNum = parseInt(card.dataset.stage);
                setActiveCard(stageNum);
                const stg = data.stages[stageNum - 1];
                if (stg) {
                    if (detailText) {
                        detailText.innerHTML = `🔍 <strong>Inspecting Step ${stageNum}: ${stg.title}</strong> — ${stg.desc}`;
                    }
                    const img = new Image();
                    img.onload = () => {
                        embedPlaceholder.style.display = 'none';
                        embedCanvas.style.display = 'block';
                        ctx.clearRect(0, 0, embedCanvas.width, embedCanvas.height);
                        ctx.drawImage(img, 0, 0, embedCanvas.width, embedCanvas.height);
                    };
                    img.src = stg.imageBase64;
                }
            };
        });

        // "View Final ROI on Canvas" button
        const btnShowFinal = document.getElementById('btn-show-canny-final-roi');
        if (btnShowFinal) {
            btnShowFinal.onclick = () => {
                displayFinalCannyRoi();
            };
        }
    }

    btnRunCannyRoi?.addEventListener('click', async () => {
        if (!state.embedFile) {
            showToast('Please upload an image first.', 'error');
            return;
        }

        btnRunCannyRoi.disabled = true;
        if (cannyRoiStatus) cannyRoiStatus.textContent = 'Computing OpenCV Grayscale Canny 4-stage pipeline...';

        const cannyStagesSection = document.getElementById('canny-stages-section');
        if (cannyStagesSection) cannyStagesSection.style.display = 'block';

        // Reset stage cards to waiting
        for (let i = 1; i <= 4; i++) {
            const imgEl = document.getElementById(`canny-stage-img-${i}`);
            const loadingEl = document.getElementById(`canny-stage-loading-${i}`);
            if (imgEl) imgEl.style.display = 'none';
            if (loadingEl) {
                loadingEl.style.display = 'flex';
                loadingEl.textContent = 'Generating...';
            }
        }

        const formData = new FormData();
        formData.append('file', state.embedFile);

        try {
            const res = await fetch('/api/stego/detect-canny-roi', {
                method: 'POST',
                body: formData
            });
            const data = await res.json();
            if (data.success) {
                if (data.roiWidth > 0 && data.roiHeight > 0) {
                    state.embedRoi = { x: data.roiX, y: data.roiY, w: data.roiWidth, h: data.roiHeight };
                }
                renderCannyPipelineStages(data);
            } else {
                if (cannyRoiStatus) cannyRoiStatus.textContent = 'Canny Error';
                showToast(data.errorMessage || 'Canny detection failed.', 'error');
            }
        } catch (e) {
            if (cannyRoiStatus) cannyRoiStatus.textContent = 'Error';
            showToast('Failed to run Canny detection: ' + e.message, 'error');
        } finally {
            btnRunCannyRoi.disabled = false;
        }
    });

    // OpenCV Benchmark Sample Pickers
    document.querySelectorAll('.btn-sample-pick').forEach(btn => {
        btn.addEventListener('click', async () => {
            const sampleName = btn.dataset.sample;
            try {
                const res = await fetch(`/samples/${sampleName}`);
                if (!res.ok) throw new Error('Sample not found');
                const blob = await res.blob();
                const file = new File([blob], sampleName, { type: blob.type || 'image/jpeg' });

                handleEmbedFile(file);
                showToast(`Loaded OpenCV benchmark: ${sampleName}`, 'info');
            } catch (err) {
                showToast('Failed to load sample: ' + err.message, 'error');
            }
        });
    });

    // ==================== KARLS Bit-Plane & Channel Matrix Controller (Constrained 0xF8) ====================
    function getKarlsMatrixConfig() {
        const getChannelBits = (ch) => {
            const master = document.getElementById(`karls-master-${ch}`)?.checked ?? true;
            if (!master) return { enabled: false, bits: [] };
            const bits = [];
            for (let b = 0; b <= 2; b++) {
                if (document.getElementById(`karls-${ch}-${b}`)?.checked) {
                    bits.push(b);
                }
            }
            return { enabled: master && bits.length > 0, bits };
        };

        const r = getChannelBits('r');
        const g = getChannelBits('g');
        const b = getChannelBits('b');

        return {
            EnableR: r.enabled,
            EnableG: g.enabled,
            EnableB: b.enabled,
            BitsR: r.bits,
            BitsG: g.bits,
            BitsB: b.bits
        };
    }

    function setKarlsMatrixConfig(cfg) {
        if (!cfg) return;
        ['r', 'g', 'b'].forEach(ch => {
            const Ch = ch.toUpperCase();
            const master = document.getElementById(`karls-master-${ch}`);
            const row = document.getElementById(`karls-row-${ch}`);
            const isEnabled = cfg[`Enable${Ch}`] ?? true;
            const bits = cfg[`Bits${Ch}`] || [];

            for (let bit = 0; bit <= 2; bit++) {
                const chk = document.getElementById(`karls-${ch}-${bit}`);
                if (chk) {
                    chk.checked = isEnabled && bits.includes(bit);
                }
            }

            const activeBitsCount = isEnabled ? bits.length : 0;
            if (master) {
                master.checked = activeBitsCount > 0;
            }

            if (row) {
                row.classList.toggle('karls-row-disabled', activeBitsCount === 0);
            }
        });

        updateKarlsMatrixStats();
    }

    function applyKarlsPreset(presetKey) {
        document.querySelectorAll('.karls-preset-btn').forEach(btn => {
            btn.classList.toggle('active', btn.dataset.preset === presetKey);
        });

        if (presetKey === 'full') {
            setKarlsMatrixConfig({
                EnableR: true, EnableG: true, EnableB: true,
                BitsR: [0, 1, 2], BitsG: [0, 1, 2], BitsB: [0, 1, 2]
            });
        } else if (presetKey === 'green-immune') {
            setKarlsMatrixConfig({
                EnableR: true, EnableG: false, EnableB: true,
                BitsR: [0, 1, 2], BitsG: [], BitsB: [0, 1, 2]
            });
        } else if (presetKey === 'stealth') {
            setKarlsMatrixConfig({
                EnableR: true, EnableG: true, EnableB: true,
                BitsR: [0], BitsG: [0], BitsB: [0]
            });
        } else if (presetKey === 'blue') {
            setKarlsMatrixConfig({
                EnableR: false, EnableG: false, EnableB: true,
                BitsR: [], BitsG: [], BitsB: [0, 1, 2]
            });
        }
    }

    function updateKarlsMatrixStats() {
        const cfg = getKarlsMatrixConfig();
        const depthR = cfg.EnableR ? cfg.BitsR.length : 0;
        const depthG = cfg.EnableG ? cfg.BitsG.length : 0;
        const depthB = cfg.EnableB ? cfg.BitsB.length : 0;
        const totalBpp = depthR + depthG + depthB;

        const updateChannelUi = (ch, depth) => {
            const elDepth = document.getElementById(`karls-depth-${ch}`);
            const master = document.getElementById(`karls-master-${ch}`);
            const row = document.getElementById(`karls-row-${ch}`);
            if (elDepth) {
                if (depth > 0) {
                    elDepth.textContent = `${depth} bpp`;
                    elDepth.className = 'badge badge-accent karls-depth-badge';
                } else {
                    elDepth.textContent = '0 bpp (Off)';
                    elDepth.className = 'badge badge-secondary karls-depth-badge';
                }
            }
            if (master) {
                master.checked = depth > 0;
            }
            if (row) {
                row.classList.toggle('karls-row-disabled', depth === 0);
            }
        };

        updateChannelUi('r', depthR);
        updateChannelUi('g', depthG);
        updateChannelUi('b', depthB);

        const elBadge = document.getElementById('karls-matrix-bpp-badge');
        const elActiveText = document.getElementById('karls-active-planes-text');

        if (elBadge) {
            elBadge.textContent = `${totalBpp} bpp (${totalBpp === 9 ? 'Max' : (totalBpp === 0 ? 'Disabled' : 'Custom')})`;
            if (totalBpp === 9) elBadge.className = 'badge badge-accent';
            else if (totalBpp === 0) elBadge.className = 'badge badge-secondary';
            else if (totalBpp <= 3) elBadge.className = 'badge badge-success';
            else elBadge.className = 'badge badge-primary';
        }

        if (elActiveText) {
            elActiveText.textContent = `R:${depthR}b G:${depthG}b B:${depthB}b (${totalBpp} bpp max)`;
        }
    }

    // Extractor KARLS Matrix Functions
    function getExtractKarlsMatrixConfig() {
        const getExtChannelBits = (ch) => {
            const master = document.getElementById(`ext-karls-master-${ch}`)?.checked ?? true;
            if (!master) return { enabled: false, bits: [] };
            const bits = [];
            for (let b = 0; b <= 2; b++) {
                if (document.getElementById(`ext-karls-${ch}-${b}`)?.checked) {
                    bits.push(b);
                }
            }
            return { enabled: master && bits.length > 0, bits };
        };

        const r = getExtChannelBits('r');
        const g = getExtChannelBits('g');
        const b = getExtChannelBits('b');

        return {
            EnableR: r.enabled,
            EnableG: g.enabled,
            EnableB: b.enabled,
            BitsR: r.bits,
            BitsG: g.bits,
            BitsB: b.bits
        };
    }

    function setExtractKarlsMatrixConfig(cfg) {
        if (!cfg) return;
        ['r', 'g', 'b'].forEach(ch => {
            const Ch = ch.toUpperCase();
            const master = document.getElementById(`ext-karls-master-${ch}`);
            const row = document.getElementById(`ext-karls-row-${ch}`);
            const isEnabled = cfg[`Enable${Ch}`] ?? true;
            const bits = cfg[`Bits${Ch}`] || [];

            for (let bit = 0; bit <= 2; bit++) {
                const chk = document.getElementById(`ext-karls-${ch}-${bit}`);
                if (chk) {
                    chk.checked = isEnabled && bits.includes(bit);
                }
            }

            const activeBitsCount = isEnabled ? bits.length : 0;
            if (master) {
                master.checked = activeBitsCount > 0;
            }

            if (row) {
                row.classList.toggle('karls-row-disabled', activeBitsCount === 0);
            }
        });

        updateExtractKarlsMatrixStats();
    }

    function applyExtractKarlsPreset(presetKey) {
        document.querySelectorAll('.ext-karls-preset-btn').forEach(btn => {
            btn.classList.toggle('active', btn.dataset.preset === presetKey);
        });

        if (presetKey === 'full') {
            setExtractKarlsMatrixConfig({
                EnableR: true, EnableG: true, EnableB: true,
                BitsR: [0, 1, 2], BitsG: [0, 1, 2], BitsB: [0, 1, 2]
            });
        } else if (presetKey === 'green-immune') {
            setExtractKarlsMatrixConfig({
                EnableR: true, EnableG: false, EnableB: true,
                BitsR: [0, 1, 2], BitsG: [], BitsB: [0, 1, 2]
            });
        } else if (presetKey === 'stealth') {
            setExtractKarlsMatrixConfig({
                EnableR: true, EnableG: true, EnableB: true,
                BitsR: [0], BitsG: [0], BitsB: [0]
            });
        } else if (presetKey === 'blue') {
            setExtractKarlsMatrixConfig({
                EnableR: false, EnableG: false, EnableB: true,
                BitsR: [], BitsG: [], BitsB: [0, 1, 2]
            });
        }
    }

    function updateExtractKarlsMatrixStats() {
        const cfg = getExtractKarlsMatrixConfig();
        const depthR = cfg.EnableR ? cfg.BitsR.length : 0;
        const depthG = cfg.EnableG ? cfg.BitsG.length : 0;
        const depthB = cfg.EnableB ? cfg.BitsB.length : 0;
        const totalBpp = depthR + depthG + depthB;

        const updateExtChannelUi = (ch, depth) => {
            const elDepth = document.getElementById(`ext-karls-depth-${ch}`);
            const master = document.getElementById(`ext-karls-master-${ch}`);
            const row = document.getElementById(`ext-karls-row-${ch}`);
            if (elDepth) {
                if (depth > 0) {
                    elDepth.textContent = `${depth} bpp`;
                    elDepth.className = 'badge badge-accent karls-depth-badge';
                } else {
                    elDepth.textContent = '0 bpp (Off)';
                    elDepth.className = 'badge badge-secondary karls-depth-badge';
                }
            }
            if (master) {
                master.checked = depth > 0;
            }
            if (row) {
                row.classList.toggle('karls-row-disabled', depth === 0);
            }
        };

        updateExtChannelUi('r', depthR);
        updateExtChannelUi('g', depthG);
        updateExtChannelUi('b', depthB);

        const elBadge = document.getElementById('extract-karls-bpp-badge');
        const extManualToggle = document.getElementById('ext-manual-matrix-toggle');
        if (elBadge) {
            if (extManualToggle && !extManualToggle.checked) {
                elBadge.textContent = '⚡ Auto-Detect';
            } else {
                elBadge.textContent = `${totalBpp} bpp (${totalBpp === 9 ? 'Default' : (totalBpp === 0 ? 'Disabled' : 'Custom')})`;
            }
        }
    }

    document.getElementById('ext-manual-matrix-toggle')?.addEventListener('change', (e) => {
        const panel = document.getElementById('ext-manual-matrix-panel');
        if (panel) panel.style.display = e.target.checked ? 'block' : 'none';
        updateExtractKarlsMatrixStats();
    });

    function syncKarlsMatrixToExtractor() {
        const cfg = getKarlsMatrixConfig();
        setExtractKarlsMatrixConfig(cfg);

        // Detect matching preset if any
        let matchedPreset = 'custom';
        if (cfg.EnableR && cfg.EnableG && cfg.EnableB &&
            cfg.BitsR.length === 3 && cfg.BitsG.length === 3 && cfg.BitsB.length === 3) {
            matchedPreset = 'full';
        } else if (cfg.EnableR && !cfg.EnableG && cfg.EnableB &&
            cfg.BitsR.length === 3 && cfg.BitsB.length === 3) {
            matchedPreset = 'green-immune';
        } else if (cfg.EnableR && cfg.EnableG && cfg.EnableB &&
            cfg.BitsR.length === 1 && cfg.BitsR[0] === 0 &&
            cfg.BitsG.length === 1 && cfg.BitsG[0] === 0 &&
            cfg.BitsB.length === 1 && cfg.BitsB[0] === 0) {
            matchedPreset = 'stealth';
        } else if (!cfg.EnableR && !cfg.EnableG && cfg.EnableB &&
            cfg.BitsB.length === 3) {
            matchedPreset = 'blue';
        }

        document.querySelectorAll('.ext-karls-preset-btn').forEach(btn => {
            btn.classList.toggle('active', btn.dataset.preset === matchedPreset);
        });
    }

    // Wire Matrix UI Event Listeners
    document.querySelectorAll('.karls-preset-btn').forEach(btn => {
        btn.addEventListener('click', () => {
            applyKarlsPreset(btn.dataset.preset);
            requestCapacityCheck();
        });
    });

    ['r', 'g', 'b'].forEach(ch => {
        const master = document.getElementById(`karls-master-${ch}`);
        const row = document.getElementById(`karls-row-${ch}`);

        master?.addEventListener('change', () => {
            const isChecked = master.checked;
            // When master is unclicked, bit 0, 1, 2 MUST be unchecked!
            // When master is clicked, check bit 0, 1, 2!
            for (let bit = 0; bit <= 2; bit++) {
                const bitChk = document.getElementById(`karls-${ch}-${bit}`);
                if (bitChk) bitChk.checked = isChecked;
            }
            if (row) {
                row.classList.toggle('karls-row-disabled', !isChecked);
            }
            document.querySelectorAll('.karls-preset-btn').forEach(b => b.classList.remove('active'));
            updateKarlsMatrixStats();
            requestCapacityCheck();
        });
    });

    document.querySelectorAll('.karls-bit-chk').forEach(chk => {
        chk.addEventListener('change', () => {
            const ch = (chk.dataset.ch || '').toLowerCase();
            const master = document.getElementById(`karls-master-${ch}`);
            const row = document.getElementById(`karls-row-${ch}`);

            // Check if ANY bit 0..2 is checked for this channel
            const anyBitChecked = [0, 1, 2].some(b => document.getElementById(`karls-${ch}-${b}`)?.checked);

            if (master) {
                master.checked = anyBitChecked;
            }
            if (row) {
                row.classList.toggle('karls-row-disabled', !anyBitChecked);
            }

            document.querySelectorAll('.karls-preset-btn').forEach(b => b.classList.remove('active'));
            updateKarlsMatrixStats();
            requestCapacityCheck();
        });
    });

    document.querySelectorAll('.ext-karls-preset-btn').forEach(btn => {
        btn.addEventListener('click', () => {
            applyExtractKarlsPreset(btn.dataset.preset);
        });
    });

    ['r', 'g', 'b'].forEach(ch => {
        const master = document.getElementById(`ext-karls-master-${ch}`);
        const row = document.getElementById(`ext-karls-row-${ch}`);

        master?.addEventListener('change', () => {
            const isChecked = master.checked;
            for (let bit = 0; bit <= 2; bit++) {
                const bitChk = document.getElementById(`ext-karls-${ch}-${bit}`);
                if (bitChk) bitChk.checked = isChecked;
            }
            if (row) {
                row.classList.toggle('karls-row-disabled', !isChecked);
            }
            document.querySelectorAll('.ext-karls-preset-btn').forEach(b => b.classList.remove('active'));
            updateExtractKarlsMatrixStats();
        });
    });

    document.querySelectorAll('.ext-karls-bit-chk').forEach(chk => {
        chk.addEventListener('change', () => {
            const ch = (chk.dataset.ch || '').toLowerCase();
            const master = document.getElementById(`ext-karls-master-${ch}`);
            const row = document.getElementById(`ext-karls-row-${ch}`);

            const anyBitChecked = [0, 1, 2].some(b => document.getElementById(`ext-karls-${ch}-${b}`)?.checked);

            if (master) {
                master.checked = anyBitChecked;
            }
            if (row) {
                row.classList.toggle('karls-row-disabled', !anyBitChecked);
            }

            document.querySelectorAll('.ext-karls-preset-btn').forEach(b => b.classList.remove('active'));
            updateExtractKarlsMatrixStats();
        });
    });

    async function requestCapacityCheck() {
        if (!state.embedFile || state.embedIsVideo) return;

        const activeMode = document.querySelector('input[name="embed-roi-mode"]:checked').value;
        const formData = new FormData();
        formData.append('file', state.embedFile);
        formData.append('roiMode', activeMode);
        formData.append('roiX', state.embedRoi.x);
        formData.append('roiY', state.embedRoi.y);
        formData.append('roiWidth', state.embedRoi.w);
        formData.append('roiHeight', state.embedRoi.h);
        formData.append('password', document.getElementById('embed-password').value || '');
        formData.append('configJson', JSON.stringify(getKarlsMatrixConfig()));

        try {
            const res = await fetch('/api/stego/capacity', {
                method: 'POST',
                body: formData
            });
            const data = await res.json();
            if (data.success) {
                state.embedAvailableCapacity = data.availableCapacityBytes;
                state.embedRoiCoverage = data.roiCoveragePercent;
                document.getElementById('stat-roi-coverage').textContent = `${data.roiCoveragePercent}%`;
                document.getElementById('stat-capacity').textContent = `${(data.availableCapacityBytes / 1024).toFixed(2)} KB`;
                updateCapacityBudget();
            }
        } catch (e) {
            console.error('Capacity check failed:', e);
        }
    }

    // Real-Time Capacity & Encryption Budget Analyzer
    function updateCapacityBudget() {
        const text = embedMessageInput?.value || '';
        const textBytes = text ? new TextEncoder().encode(text).length : 0;
        const logoBytes = state.embedLogoFile ? state.embedLogoFile.size : 0;

        // Container & Cryptographic Overhead:
        // Magic(5) + Ver(1) + Salt(16) + Nonce(12) + Tag(16) + Len(4) + HMAC(32) = 86 B
        // Dual payload (with logo) has additional 8 B length framing = 94 B
        const hasPayload = textBytes > 0 || logoBytes > 0;
        const overheadBytes = hasPayload ? (logoBytes > 0 ? 94 : 86) : 0;
        const totalBytes = hasPayload ? (textBytes + logoBytes + overheadBytes) : 0;

        const availableBytes = state.embedAvailableCapacity || 0;
        const coveragePercent = state.embedRoiCoverage !== undefined ? state.embedRoiCoverage : 100;

        // UI DOM Elements
        const textElem = document.getElementById('budget-text-size');
        const logoElem = document.getElementById('budget-logo-size');
        const overheadElem = document.getElementById('budget-overhead-size');
        const totalElem = document.getElementById('budget-total-size');
        const roiCapElem = document.getElementById('budget-roi-capacity');
        const roiCovElem = document.getElementById('budget-roi-coverage');
        const statusBadge = document.getElementById('budget-status-badge');
        const progressFill = document.getElementById('budget-progress-fill');
        const meterUsedText = document.getElementById('budget-meter-used-text');
        const meterPercentText = document.getElementById('budget-meter-percent-text');
        const meterMaxText = document.getElementById('budget-meter-max-text');
        const alertBox = document.getElementById('budget-alert-box');
        const alertMsg = document.getElementById('budget-alert-msg');
        const statPayload = document.getElementById('stat-total-payload');

        // 1. Text payload size
        if (textElem) {
            if (textBytes > 0) {
                textElem.innerHTML = `${(textBytes / 1024).toFixed(2)} KB <small class="text-dim">(${textBytes.toLocaleString()} B)</small>`;
            } else {
                textElem.innerHTML = '0.00 KB <small class="text-dim">(0 B)</small>';
            }
        }

        // 2. Logo size
        if (logoElem) {
            if (logoBytes > 0) {
                logoElem.innerHTML = `${(logoBytes / 1024).toFixed(2)} KB <small class="text-dim">(${logoBytes.toLocaleString()} B)</small>`;
            } else {
                logoElem.innerHTML = '0.00 KB <small class="text-dim">(No Logo)</small>';
            }
        }

        // 3. Overhead
        if (overheadElem) {
            if (hasPayload) {
                overheadElem.innerHTML = `${(overheadBytes / 1024).toFixed(2)} KB <small class="text-dim">(${overheadBytes} B: AES-GCM+HMAC)</small>`;
            } else {
                overheadElem.innerHTML = '0.09 KB <small class="text-dim">(86 B when active)</small>';
            }
        }

        // 4. Total data for encryption
        if (totalElem) {
            if (totalBytes > 0) {
                totalElem.innerHTML = `<strong>${(totalBytes / 1024).toFixed(2)} KB</strong> <small class="text-dim">(${totalBytes.toLocaleString()} B)</small>`;
            } else {
                totalElem.innerHTML = '<strong>0.00 KB</strong> <small class="text-dim">(0 B)</small>';
            }
        }

        // 5. Selected ROI Capacity
        if (roiCapElem) {
            roiCapElem.innerHTML = `<strong>${(availableBytes / 1024).toFixed(2)} KB</strong> <small class="text-dim">(${availableBytes.toLocaleString()} B)</small>`;
        }
        if (roiCovElem) {
            roiCovElem.textContent = `${typeof coveragePercent === 'number' ? coveragePercent.toFixed(2) : coveragePercent}%`;
        }

        // Meter labels
        if (meterUsedText) {
            meterUsedText.textContent = `Payload: ${(totalBytes / 1024).toFixed(2)} KB`;
        }
        if (meterMaxText) {
            meterMaxText.textContent = `Max: ${(availableBytes / 1024).toFixed(2)} KB`;
        }

        // Preview stat-ribbon payload
        if (statPayload) {
            statPayload.textContent = `${(totalBytes / 1024).toFixed(2)} KB`;
            if (availableBytes > 0 && totalBytes > availableBytes) {
                statPayload.style.color = 'var(--danger)';
            } else {
                statPayload.style.color = 'var(--primary)';
            }
        }

        // Visual checks and alerts
        if (availableBytes <= 0) {
            if (progressFill) {
                progressFill.style.width = '0%';
                progressFill.style.background = 'var(--primary)';
            }
            if (meterPercentText) meterPercentText.textContent = '0.0% of ROI';
            if (statusBadge) {
                statusBadge.className = 'budget-badge badge-secondary';
                statusBadge.textContent = '⚪ Upload Carrier Image';
            }
            if (alertBox) alertBox.style.display = 'none';
            return;
        }

        const usagePercent = (totalBytes / availableBytes) * 100;
        if (meterPercentText) {
            meterPercentText.textContent = `${usagePercent.toFixed(1)}% of ROI`;
        }

        if (!hasPayload) {
            if (progressFill) {
                progressFill.style.width = '0%';
                progressFill.style.background = 'var(--primary)';
            }
            if (statusBadge) {
                statusBadge.className = 'budget-badge badge-secondary';
                statusBadge.textContent = '⚪ Ready for Data';
            }
            if (alertBox) alertBox.style.display = 'none';
        } else if (totalBytes <= availableBytes) {
            const visualWidth = Math.max(2, Math.min(100, usagePercent));
            if (progressFill) {
                progressFill.style.width = `${visualWidth}%`;
                if (usagePercent < 80) {
                    progressFill.style.background = 'linear-gradient(90deg, #0284c7, #0ea5e9, #00ffe6)';
                } else {
                    progressFill.style.background = 'linear-gradient(90deg, #f59e0b, #d97706)';
                }
            }
            if (statusBadge) {
                if (usagePercent < 80) {
                    statusBadge.className = 'budget-badge badge-success';
                    statusBadge.textContent = `✅ Space Available (${usagePercent.toFixed(1)}%)`;
                } else {
                    statusBadge.className = 'budget-badge badge-warning';
                    statusBadge.textContent = `⚡ Nearing Limit (${usagePercent.toFixed(1)}%)`;
                }
            }
            if (alertBox) alertBox.style.display = 'none';
        } else {
            // OVERFLOW / INSUFFICIENT CAPACITY
            const exceededBytes = totalBytes - availableBytes;
            const exceededKb = (exceededBytes / 1024).toFixed(2);
            const reqKb = (totalBytes / 1024).toFixed(2);
            const availKb = (availableBytes / 1024).toFixed(2);

            if (progressFill) {
                progressFill.style.width = '100%';
                progressFill.style.background = 'linear-gradient(90deg, #ef4444, #dc2626)';
            }
            if (statusBadge) {
                statusBadge.className = 'budget-badge badge-danger';
                statusBadge.textContent = `⚠️ Over Capacity (${usagePercent.toFixed(1)}%)`;
            }
            if (alertBox) {
                alertBox.style.display = 'flex';
                if (alertMsg) {
                    alertMsg.innerHTML = `The selected ROI area only holds <strong>${availKb} KB</strong> (${availableBytes.toLocaleString()} B), but total encryption payload requires <strong>${reqKb} KB</strong> (${totalBytes.toLocaleString()} B). It is exceeded by <strong style="color:var(--danger)">+${exceededKb} KB (${exceededBytes.toLocaleString()} B)</strong>.<br><span style="margin-top:4px;display:inline-block;font-size:0.75rem;">💡 <em>Please enlarge the ROI area or reduce the text / logo size.</em></span>`;
                }
            }
        }

        // Mirror to Step 3: Integrated KARLS Matrix Payload Allocation Widget
        const kBadge = document.getElementById('karls-matrix-budget-badge');
        const kFill = document.getElementById('karls-matrix-progress-fill');
        const kUsed = document.getElementById('karls-matrix-used-text');
        const kPercent = document.getElementById('karls-matrix-percent-text');
        const kMax = document.getElementById('karls-matrix-max-text');
        const kCov = document.getElementById('karls-matrix-coverage-text');
        const kCap = document.getElementById('karls-matrix-cap-text');
        const kReq = document.getElementById('karls-matrix-req-text');
        const kAlert = document.getElementById('karls-matrix-budget-alert');
        const kAlertMsg = document.getElementById('karls-matrix-budget-alert-msg');

        if (kUsed) kUsed.textContent = `Payload: ${(totalBytes / 1024).toFixed(2)} KB`;
        if (kMax) kMax.textContent = `Max: ${(availableBytes / 1024).toFixed(2)} KB`;
        if (kCap) kCap.textContent = `${(availableBytes / 1024).toFixed(2)} KB`;
        if (kReq) kReq.textContent = `${(totalBytes / 1024).toFixed(2)} KB`;
        if (kCov) kCov.textContent = `${typeof coveragePercent === 'number' ? coveragePercent.toFixed(2) : coveragePercent}%`;

        if (availableBytes <= 0) {
            if (kFill) { kFill.style.width = '0%'; kFill.style.background = 'var(--primary)'; }
            if (kPercent) kPercent.textContent = '0.0% of ROI';
            if (kBadge) { kBadge.className = 'badge badge-secondary'; kBadge.textContent = '⚪ Upload Carrier'; }
            if (kAlert) kAlert.style.display = 'none';
        } else if (!hasPayload) {
            if (kFill) { kFill.style.width = '0%'; kFill.style.background = 'var(--primary)'; }
            if (kPercent) kPercent.textContent = '0.0% of ROI';
            if (kBadge) { kBadge.className = 'badge badge-secondary'; kBadge.textContent = '⚪ Ready for Data'; }
            if (kAlert) kAlert.style.display = 'none';
        } else if (totalBytes <= availableBytes) {
            const visualWidth = Math.max(2, Math.min(100, usagePercent));
            if (kFill) {
                kFill.style.width = `${visualWidth}%`;
                kFill.style.background = usagePercent < 80 ? 'linear-gradient(90deg, #0284c7, #0ea5e9, #00ffe6)' : 'linear-gradient(90deg, #f59e0b, #d97706)';
            }
            if (kPercent) kPercent.textContent = `${usagePercent.toFixed(1)}% of ROI`;
            if (kBadge) {
                kBadge.className = usagePercent < 80 ? 'badge badge-success' : 'badge badge-warning';
                kBadge.textContent = usagePercent < 80 ? `✅ Space Fit (${usagePercent.toFixed(1)}%)` : `⚡ Nearing Limit (${usagePercent.toFixed(1)}%)`;
            }
            if (kAlert) kAlert.style.display = 'none';
        } else {
            const exceededBytes = totalBytes - availableBytes;
            const exceededKb = (exceededBytes / 1024).toFixed(2);
            const reqKb = (totalBytes / 1024).toFixed(2);
            const availKb = (availableBytes / 1024).toFixed(2);
            if (kFill) { kFill.style.width = '100%'; kFill.style.background = 'linear-gradient(90deg, #ef4444, #dc2626)'; }
            if (kPercent) kPercent.textContent = `${usagePercent.toFixed(1)}% of ROI`;
            if (kBadge) { kBadge.className = 'badge badge-danger'; kBadge.textContent = `⚠️ Over Cap (${usagePercent.toFixed(1)}%)`; }
            if (kAlert) {
                kAlert.style.display = 'flex';
                if (kAlertMsg) {
                    kAlertMsg.innerHTML = `Payload (<strong>${reqKb} KB</strong>) exceeds ROI capacity (<strong>${availKb} KB</strong>) by <strong style="color:var(--danger)">+${exceededKb} KB</strong>! Please enlarge ROI or enable more bits/channels.`;
                }
            }
        }
    }

    // Embed Execution
    btnExecuteEmbed.addEventListener('click', async () => {
        if (!state.embedFile) {
            showToast('Please upload a carrier image first.', 'error');
            return;
        }

        const pwd = embedPasswordInput.value;
        if (!pwd) {
            showToast('Please enter an encryption password.', 'error');
            return;
        }

        const msg = embedMessageInput.value;
        if (!msg && !state.embedLogoFile) {
            showToast('Please enter a secret message or attach a logo.', 'error');
            return;
        }

        // Capacity overflow pre-check
        const textBytes = msg ? new TextEncoder().encode(msg).length : 0;
        const logoBytes = state.embedLogoFile ? state.embedLogoFile.size : 0;
        const overheadBytes = logoBytes > 0 ? 94 : 86;
        const minTextOverhead = textBytes + overheadBytes;

        // If the text message alone exceeds capacity, error out
        if (state.embedAvailableCapacity > 0 && minTextOverhead > state.embedAvailableCapacity) {
            const exceeded = ((minTextOverhead - state.embedAvailableCapacity) / 1024).toFixed(2);
            showToast(`⚠️ Cannot Embed: Text message (${(minTextOverhead / 1024).toFixed(2)} KB) exceeds ROI capacity (${(state.embedAvailableCapacity / 1024).toFixed(2)} KB) by +${exceeded} KB! Please expand ROI.`, 'error');
            return;
        }

        // If raw logo is attached and total exceeds capacity, backend adaptively fits the highest possible HD resolution
        if (state.embedLogoFile && state.embedAvailableCapacity > 0 && (textBytes + logoBytes + overheadBytes) > state.embedAvailableCapacity) {
            showToast(`ℹ️ Notice: Logo exceeds raw capacity. KARLS Engine will adaptively preserve the maximum possible HD resolution that fits the ROI.`, 'info');
        }

        const activeMode = document.querySelector('input[name="embed-roi-mode"]:checked').value;
        const format = document.querySelector('input[name="output-format"]:checked').value;

        btnExecuteEmbed.disabled = true;
        btnExecuteEmbed.textContent = '⏳ Executing KARLS Stego Engine...';

        const formData = new FormData();
        formData.append('file', state.embedFile);
        formData.append('password', pwd);
        formData.append('message', msg || ' ');
        formData.append('roiMode', activeMode);
        formData.append('roiX', state.embedRoi.x);
        formData.append('roiY', state.embedRoi.y);
        formData.append('roiWidth', state.embedRoi.w);
        formData.append('roiHeight', state.embedRoi.h);
        formData.append('outputFormat', format);
        formData.append('configJson', JSON.stringify(getKarlsMatrixConfig()));

        if (state.embedLogoFile) {
            formData.append('logoFile', state.embedLogoFile);
        }

        try {
            const res = await fetch('/api/stego/embed', {
                method: 'POST',
                body: formData
            });

            const data = await res.json();
            if (data.success) {
                state.lastStegoBlob = dataUrlToBlob(data.previewBase64);
                state.lastStegoFileName = data.fileName;
                state.lastEmbeddedRoiMode = activeMode;

                resultFilename.textContent = data.fileName;
                embedSuccessCard.style.display = 'flex';

                document.getElementById('stat-roi-coverage').textContent = `${data.roiCoverage}%`;
                document.getElementById('stat-capacity').textContent = `${(data.availableCapacity / 1024).toFixed(2)} KB`;
                state.embedAvailableCapacity = data.availableCapacity;
                state.embedRoiCoverage = data.roiCoverage;
                updateCapacityBudget();

                const logoMsg = data.hasLogo ? ' (including Secret Logo Image)' : '';
                showToast(`Success! ${data.payloadSize} bytes embedded into ROI${logoMsg}.`, 'success');
            } else {
                showToast(data.errorMessage || 'Embedding failed.', 'error');
            }
        } catch (e) {
            showToast('Error during embedding: ' + e.message, 'error');
        } finally {
            btnExecuteEmbed.disabled = false;
            btnExecuteEmbed.innerHTML = `<svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.5"><path d="M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10z"/><polyline points="9 12 11 14 15 10"/></svg> Embed Secret & Generate Stego Media`;
        }
    });

    btnDownloadStego.addEventListener('click', () => {
        if (!state.lastStegoBlob) return;
        triggerDownload(state.lastStegoBlob, state.lastStegoFileName || 'stego.png');
    });

    btnSendToExtractor?.addEventListener('click', () => {
        if (!state.lastStegoBlob) return;
        const pwd = document.getElementById('embed-password').value;

        const stegoFile = new File([state.lastStegoBlob], state.lastStegoFileName, { type: state.lastStegoBlob.type });
        handleExtractFile(stegoFile);

        document.getElementById('extract-password').value = pwd;
        syncKarlsMatrixToExtractor();

        switchImageTab('tab-extract');
        showToast('Stego media loaded into Extractor. Auto-Detect is enabled!', 'info');
    });

    btnSendToComparator?.addEventListener('click', () => {
        if (!state.embedFile || !state.lastStegoBlob) return;
        state.compareOrigFile = state.embedFile;
        state.compareStegoFile = new File([state.lastStegoBlob], state.lastStegoFileName, { type: state.lastStegoBlob.type });
        state.compareRoiMode = state.lastEmbeddedRoiMode || document.querySelector('input[name="embed-roi-mode"]:checked')?.value || 'auto';

        const radioToSelect = document.querySelector(`input[name="compare-roi-mode"][value="${state.compareRoiMode}"]`);
        if (radioToSelect) {
            radioToSelect.checked = true;
        }

        document.getElementById('compare-orig-filename').textContent = state.embedFile.name;
        document.getElementById('compare-stego-filename').textContent = state.lastStegoFileName;

        if (typeof refreshSplitImages === 'function') {
            refreshSplitImages();
        }

        switchImageTab('tab-compare');
        document.getElementById('btn-run-compare').click();
    });

    // ==================== Unified Extract Secret Station (KARLS Auto-Detect) ====================
    const extractDropzone = document.getElementById('extract-dropzone');
    const extractFileInput = document.getElementById('extract-file-input');
    const extractFileInfo = document.getElementById('extract-file-info');
    const extractFilename = document.getElementById('extract-filename');
    const extractFilesize = document.getElementById('extract-filesize');
    const btnExecuteExtract = document.getElementById('btn-execute-extract');
    const extractedMessageDisplay = document.getElementById('extracted-message-display');
    const extractedLogoSection = document.getElementById('extracted-logo-section');
    const extractedLogoDisplay = document.getElementById('extracted-logo-display');
    const btnDownloadExtractedLogo = document.getElementById('btn-download-extracted-logo');
    const extractSecurityCard = document.getElementById('extract-security-card');
    const extractStatusBadge = document.getElementById('extract-status-badge');
    const btnCopyExtracted = document.getElementById('btn-copy-extracted');

    extractDropzone?.addEventListener('click', () => extractFileInput?.click());
    extractDropzone?.addEventListener('dragover', (e) => { e.preventDefault(); extractDropzone.classList.add('dragover'); });
    extractDropzone?.addEventListener('dragleave', () => extractDropzone.classList.remove('dragover'));
    extractDropzone?.addEventListener('drop', (e) => {
        e.preventDefault();
        extractDropzone.classList.remove('dragover');
        if (e.dataTransfer.files.length) handleExtractFile(e.dataTransfer.files[0]);
    });
    extractFileInput?.addEventListener('change', () => {
        if (extractFileInput.files.length) handleExtractFile(extractFileInput.files[0]);
    });

    function handleExtractFile(file) {
        state.extractFile = file;
        if (extractFilename) extractFilename.textContent = file.name;
        if (extractFilesize) extractFilesize.textContent = formatBytes(file.size);
        if (extractFileInfo) extractFileInfo.style.display = 'flex';
        showToast(`📁 File selected for extraction: ${file.name}`, 'info');
    }

    // KARLS Extract Execute (always auto-detects ROI)
    btnExecuteExtract?.addEventListener('click', async () => {
        if (!state.extractFile) {
            showToast('Please upload a stego image or video file.', 'error');
            return;
        }
        const pwd = document.getElementById('extract-password')?.value;
        if (!pwd) {
            showToast('Please enter the secret password.', 'error');
            return;
        }

        btnExecuteExtract.disabled = true;
        btnExecuteExtract.textContent = '⏳ Decrypting & Reconstructing Payload...';

        const formData = new FormData();
        formData.append('file', state.extractFile);
        formData.append('password', pwd);
        formData.append('roiMode', 'auto');
        formData.append('roiX', 0);
        formData.append('roiY', 0);
        formData.append('roiWidth', 0);
        formData.append('roiHeight', 0);
        const useManualExtMatrix = document.getElementById('ext-manual-matrix-toggle')?.checked === true;
        formData.append('configJson', useManualExtMatrix ? JSON.stringify(getExtractKarlsMatrixConfig()) : 'auto');

        try {
            const res = await fetch('/api/stego/extract', {
                method: 'POST',
                body: formData
            });

            const data = await res.json();
            if (data.success) {
                extractedMessageDisplay.innerHTML = `<pre style="margin:0; font-family:var(--font-mono); white-space:pre-wrap;">${escapeHtml(data.message)}</pre>`;

                // Reset to KARLS security badges
                const secLblHmac = document.getElementById('sec-lbl-hmac');
                const secHmac = document.getElementById('sec-hmac');
                const secLblAes = document.getElementById('sec-lbl-aes');
                const secAes = document.getElementById('sec-aes');
                const secItemDetails = document.getElementById('sec-item-details');

                if (secLblHmac) secLblHmac.textContent = 'HMAC-SHA256 Integrity:';
                if (secHmac) {
                    secHmac.textContent = 'VERIFIED (100% Intact)';
                    secHmac.className = 'sec-val verified';
                }
                if (secLblAes) secLblAes.textContent = 'AES-256-GCM Auth Tag:';
                if (secAes) {
                    secAes.textContent = 'AUTHENTICATED';
                    secAes.className = 'sec-val verified';
                }
                if (secItemDetails) {
                    const matText = data.detectedMatrix || '';
                    const roiText = data.detectedRoi ? `${data.detectedRoi.type} (${data.detectedRoi.width}×${data.detectedRoi.height})` : '';
                    if (matText || roiText) {
                        secItemDetails.style.display = 'block';
                        secItemDetails.textContent = [roiText ? `ROI: ${roiText}` : '', matText ? `RGB Matrix: ${matText}` : ''].filter(Boolean).join(' • ');
                    } else {
                        secItemDetails.style.display = 'none';
                    }
                }

                if (extractSecurityCard) extractSecurityCard.style.display = 'flex';
                if (extractStatusBadge) {
                    extractStatusBadge.textContent = 'Decrypted 100%';
                    extractStatusBadge.className = 'badge badge-accent';
                }
                if (btnCopyExtracted) btnCopyExtracted.style.display = 'inline-block';

                if (data.detectedRoi) {
                    showToast(`⚡ ROI Auto-Detected: [${data.detectedRoi.type}] (${data.detectedRoi.width}×${data.detectedRoi.height}px)`, 'success');
                }

                const logoSrc = data.logoBase64 || data.logoImageBase64;
                if (logoSrc) {
                    if (extractedLogoDisplay) extractedLogoDisplay.src = logoSrc;
                    if (extractedLogoSection) extractedLogoSection.style.display = 'block';

                    const extImg = new Image();
                    extImg.onload = () => {
                        const infoEl = document.getElementById('extracted-logo-info');
                        const estBytes = Math.round((logoSrc.length - logoSrc.indexOf(',') - 1) * 3 / 4);
                        if (infoEl) {
                            infoEl.textContent = `HD: ${extImg.naturalWidth}×${extImg.naturalHeight}px (${(estBytes / 1024).toFixed(2)} KB)`;
                        }
                    };
                    extImg.src = logoSrc;

                    if (btnDownloadExtractedLogo) {
                        btnDownloadExtractedLogo.onclick = () => {
                            triggerDownload(logoSrc, 'extracted_secret_logo.png');
                        };
                    }
                } else {
                    if (extractedLogoSection) extractedLogoSection.style.display = 'none';
                }

                showToast('Secret payload decrypted successfully via KARLS engine!', 'success');
            } else {
                extractedMessageDisplay.innerHTML = `<em>${escapeHtml(data.errorMessage || 'Decryption failed.')}</em>`;
                if (extractedLogoSection) extractedLogoSection.style.display = 'none';
                if (extractSecurityCard) extractSecurityCard.style.display = 'none';
                if (extractStatusBadge) {
                    extractStatusBadge.textContent = 'Failed';
                    extractStatusBadge.className = 'badge badge-danger';
                }
                showToast(data.errorMessage || 'Extraction failed.', 'error');
            }
        } catch (e) {
            showToast('Error during extraction: ' + e.message, 'error');
        } finally {
            btnExecuteExtract.disabled = false;
            btnExecuteExtract.innerHTML = `<svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.5"><rect x="3" y="11" width="18" height="11" rx="2" ry="2"/><path d="M7 11V7a5 5 0 0 1 10 0v4"/></svg> Decrypt & Extract Secret Payload (KARLS)`;
        }
    });

    // ==================== Custom LSB Tab 2 Extraction Logic ====================
    const clsbExtPresets = {
        stealth: { R: [], G: [], B: [0] },
        balanced: { R: [0], G: [0], B: [0, 1] },
        high: { R: [0, 1, 2], G: [0, 1, 2], B: [0, 1, 2] },
        red: { R: [0, 1], G: [], B: [] },
        green: { R: [], G: [0, 1], B: [] },
        blue: { R: [], G: [], B: [0, 1, 2] }
    };

    function getClsbExtConfig() {
        const bitsR = [], bitsG = [], bitsB = [];
        for (let b = 0; b <= 3; b++) {
            if (document.getElementById(`clsb-ext-r-${b}`)?.checked) bitsR.push(b);
            if (document.getElementById(`clsb-ext-g-${b}`)?.checked) bitsG.push(b);
            if (document.getElementById(`clsb-ext-b-${b}`)?.checked) bitsB.push(b);
        }
        return {
            EnableR: bitsR.length > 0,
            EnableG: bitsG.length > 0,
            EnableB: bitsB.length > 0,
            BitsR: bitsR,
            BitsG: bitsG,
            BitsB: bitsB
        };
    }

    function updateClsbExtBppBadge() {
        const cfg = getClsbExtConfig();
        const total = cfg.BitsR.length + cfg.BitsG.length + cfg.BitsB.length;
        const badge = document.getElementById('clsb-ext-bpp-badge');
        if (badge) badge.textContent = `${total} bpp`;
    }

    // Checkboxes change listener
    for (let b = 0; b <= 3; b++) {
        ['r', 'g', 'b'].forEach(ch => {
            document.getElementById(`clsb-ext-${ch}-${b}`)?.addEventListener('change', () => {
                document.querySelectorAll('[data-ext-preset]').forEach(btn => btn.classList.remove('active'));
                updateClsbExtBppBadge();
            });
        });
    }

    // Preset buttons click listener
    document.querySelectorAll('[data-ext-preset]').forEach(btn => {
        btn.addEventListener('click', () => {
            const p = clsbExtPresets[btn.dataset.extPreset];
            if (!p) return;
            for (let b = 0; b <= 3; b++) {
                ['R', 'G', 'B'].forEach(ch => {
                    const chk = document.getElementById(`clsb-ext-${ch.toLowerCase()}-${b}`);
                    if (chk) chk.checked = p[ch].includes(b);
                });
            }
            document.querySelectorAll('[data-ext-preset]').forEach(b => b.classList.remove('active'));
            btn.classList.add('active');
            updateClsbExtBppBadge();
        });
    });

    // ROI mode radio change for Custom LSB
    const clsbExtRoiRadios = document.querySelectorAll('input[name="clsb-ext-roi-mode"]');
    const clsbExtManualRoiControls = document.getElementById('clsb-ext-manual-roi-controls');
    clsbExtRoiRadios.forEach(radio => {
        radio.addEventListener('change', () => {
            if (clsbExtManualRoiControls) clsbExtManualRoiControls.style.display = (radio.value === 'manual') ? 'block' : 'none';
        });
    });

    // Password Eye Toggle
    const btnToggleClsbExtPwd = document.getElementById('btn-toggle-clsb-ext-pwd');
    btnToggleClsbExtPwd?.addEventListener('click', () => {
        const inp = document.getElementById('clsb-ext-password');
        if (inp) inp.type = (inp.type === 'password') ? 'text' : 'password';
    });

    // Button Execute Custom LSB Extraction
    const btnExecuteClsbExtract = document.getElementById('btn-execute-clsb-extract');
    btnExecuteClsbExtract?.addEventListener('click', async () => {
        if (!state.extractFile) {
            showToast('Please upload a stego image or video file.', 'error');
            return;
        }

        const config = getClsbExtConfig();
        const totalBits = config.BitsR.length + config.BitsG.length + config.BitsB.length;
        if (totalBits === 0) {
            showToast('Please select at least one bit plane in the RGB matrix.', 'warning');
            return;
        }

        const pwd = document.getElementById('clsb-ext-password')?.value.trim() || '';
        const activeRoiRadio = document.querySelector('input[name="clsb-ext-roi-mode"]:checked');
        const roiMode = activeRoiRadio ? activeRoiRadio.value : 'full';
        const rx = parseInt(document.getElementById('clsb-ext-roi-x')?.value || '0', 10) || 0;
        const ry = parseInt(document.getElementById('clsb-ext-roi-y')?.value || '0', 10) || 0;
        const rw = parseInt(document.getElementById('clsb-ext-roi-w')?.value || '0', 10) || 0;
        const rh = parseInt(document.getElementById('clsb-ext-roi-h')?.value || '0', 10) || 0;

        const origBtnText = btnExecuteClsbExtract.innerHTML;
        btnExecuteClsbExtract.disabled = true;
        btnExecuteClsbExtract.innerHTML = '<span class="loading-spinner"></span> Extracting Custom LSB Bits...';

        try {
            const formData = new FormData();
            formData.append('file', state.extractFile);
            formData.append('configJson', JSON.stringify(config));
            if (pwd) formData.append('password', pwd);
            formData.append('roiMode', roiMode);
            formData.append('roiX', rx);
            formData.append('roiY', ry);
            formData.append('roiWidth', rw);
            formData.append('roiHeight', rh);

            const res = await fetch('/api/stego/custom-lsb/extract', {
                method: 'POST',
                body: formData
            });

            const data = await res.json();
            if (!res.ok || !data.success) {
                throw new Error(data.errorMessage || 'Custom LSB Extraction failed. Ensure matrix channels, bit planes, ROI, and password match.');
            }

            extractedMessageDisplay.innerHTML = `<pre style="margin:0; font-family:var(--font-mono); white-space:pre-wrap;">${escapeHtml(data.message || '(No text message - binary payload only)')}</pre>`;
            if (btnCopyExtracted) btnCopyExtracted.style.display = data.message ? 'inline-block' : 'none';

            // Security card info
            const secLblHmac = document.getElementById('sec-lbl-hmac');
            const secHmac = document.getElementById('sec-hmac');
            const secLblAes = document.getElementById('sec-lbl-aes');
            const secAes = document.getElementById('sec-aes');
            const secItemDetails = document.getElementById('sec-item-details');
            const secValDetails = document.getElementById('sec-val-details');

            if (secLblHmac) secLblHmac.textContent = 'CRC16 Integrity:';
            if (secHmac) {
                secHmac.textContent = 'VERIFIED ✓ (0 Bit Errors)';
                secHmac.className = 'sec-val verified';
            }
            if (secLblAes) secLblAes.textContent = 'CLSB Packaging:';
            if (secAes) {
                secAes.textContent = data.isEncrypted ? 'AES-256-GCM (Authenticated)' : 'Plaintext (Unencrypted)';
                secAes.className = 'sec-val verified';
            }
            if (secItemDetails) secItemDetails.style.display = 'flex';
            if (secValDetails) secValDetails.textContent = `${formatBytes(data.payloadBytesExtracted)} extracted`;

            if (extractSecurityCard) extractSecurityCard.style.display = 'flex';
            if (extractStatusBadge) {
                extractStatusBadge.textContent = 'Decrypted 100% (CRC16 ✓)';
                extractStatusBadge.className = 'badge badge-success';
            }

            // Extracted Secret Logo
            if (data.hasLogo && data.logoBase64) {
                if (extractedLogoDisplay) extractedLogoDisplay.src = data.logoBase64;
                if (extractedLogoSection) extractedLogoSection.style.display = 'block';

                const extImg = new Image();
                extImg.onload = () => {
                    const infoEl = document.getElementById('extracted-logo-info');
                    if (infoEl) {
                        infoEl.textContent = `Logo: ${extImg.naturalWidth}×${extImg.naturalHeight}px (${formatBytes(data.payloadBytesExtracted)})`;
                    }
                };
                extImg.src = data.logoBase64;

                if (btnDownloadExtractedLogo) {
                    btnDownloadExtractedLogo.onclick = () => {
                        triggerDownload(data.logoBase64, 'extracted_secret_logo.png');
                    };
                }
            } else {
                if (extractedLogoSection) extractedLogoSection.style.display = 'none';
            }

            const logoText = data.hasLogo ? ' and secret watermark logo' : '';
            showToast(`🔓 Custom LSB secret${logoText} extracted successfully! (${data.payloadBytesExtracted} bytes)`, 'success');
        } catch (err) {
            console.error('Custom LSB Extract error:', err);
            extractedMessageDisplay.innerHTML = `<em>${escapeHtml(err.message)}</em>`;
            if (extractedLogoSection) extractedLogoSection.style.display = 'none';
            if (extractSecurityCard) extractSecurityCard.style.display = 'none';
            if (extractStatusBadge) {
                extractStatusBadge.textContent = 'Failed';
                extractStatusBadge.className = 'badge badge-danger';
            }
            showToast(err.message, 'error');
        } finally {
            btnExecuteClsbExtract.disabled = false;
            btnExecuteClsbExtract.innerHTML = origBtnText;
        }
    });

    btnCopyExtracted?.addEventListener('click', () => {
        const txt = extractedMessageDisplay.textContent;
        if (txt) {
            navigator.clipboard.writeText(txt);
            showToast('Copied to clipboard!', 'info');
        }
    });

    // ==================== Visual Comparator & Split-Screen Slider ====================
    const compareOrigDropzone = document.getElementById('compare-orig-dropzone');
    const compareOrigInput = document.getElementById('compare-orig-input');
    const compareStegoDropzone = document.getElementById('compare-stego-dropzone');
    const compareStegoInput = document.getElementById('compare-stego-input');
    const btnRunCompare = document.getElementById('btn-run-compare');
    const btnCompareLoadKarls = document.getElementById('btn-compare-load-karls');

    const splitViewContainer = document.getElementById('split-view-container');
    const splitRangeInput = document.getElementById('split-range-input');
    const splitDividerLine = document.getElementById('split-divider-line');
    const splitBadgeLeft = document.getElementById('split-badge-left');
    const splitBadgeRight = document.getElementById('split-badge-right');
    const splitPosReadout = document.getElementById('split-pos-readout');
    const splitPlaceholder = document.getElementById('split-placeholder');
    const splitImgOrig = document.getElementById('split-img-orig');
    const splitImgStego = document.getElementById('split-img-stego');
    const splitPresetBtns = document.querySelectorAll('.btn-split-preset');

    // Split Inspector HUD Elements
    const compInspCoords = document.getElementById('comp-insp-coords');
    const compInspStatusBadge = document.getElementById('comp-insp-status-badge');
    const compSwatchOri = document.getElementById('comp-swatch-ori');
    const compInspRgbOri = document.getElementById('comp-insp-rgb-ori');
    const compSwatchStego = document.getElementById('comp-swatch-stego');
    const compInspRgbStego = document.getElementById('comp-insp-rgb-stego');
    const compInspDelta = document.getElementById('comp-insp-delta');
    const compInspDeltaBadge = document.getElementById('comp-insp-delta-badge');

    // Offscreen pixel cache for 0ms split inspector & instant RGB Delta Heatmap
    const compOffCanvasOri = document.createElement('canvas');
    const compOffCtxOri = compOffCanvasOri.getContext('2d');
    const compOffCanvasStego = document.createElement('canvas');
    const compOffCtxStego = compOffCanvasStego.getContext('2d');
    let compOriImageData = null;
    let compStegoImageData = null;

    // Generates 35x amplified true RGB channel delta heatmap (Red = R, Green = G, Blue = B)
    function generateRgbDeltaHeatmap() {
        if (!compOriImageData || !compStegoImageData) {
            const sOrig = document.getElementById('split-img-orig');
            const sStego = document.getElementById('split-img-stego');
            if (sOrig && sStego && sOrig.naturalWidth > 0 && sStego.naturalWidth > 0) {
                try {
                    const c1 = document.createElement('canvas');
                    c1.width = sOrig.naturalWidth;
                    c1.height = sOrig.naturalHeight;
                    const ctx1 = c1.getContext('2d');
                    ctx1.drawImage(sOrig, 0, 0);
                    compOriImageData = ctx1.getImageData(0, 0, c1.width, c1.height);

                    const c2 = document.createElement('canvas');
                    c2.width = sStego.naturalWidth;
                    c2.height = sStego.naturalHeight;
                    const ctx2 = c2.getContext('2d');
                    ctx2.drawImage(sStego, 0, 0);
                    compStegoImageData = ctx2.getImageData(0, 0, c2.width, c2.height);
                } catch (e) {
                    return null;
                }
            } else {
                return null;
            }
        }
        const w = compOriImageData.width;
        const h = compOriImageData.height;
        if (w <= 0 || h <= 0) return null;

        const canvas = document.createElement('canvas');
        canvas.width = w;
        canvas.height = h;
        const ctx = canvas.getContext('2d');
        const diffImg = ctx.createImageData(w, h);

        const srcO = compOriImageData.data;
        const srcS = compStegoImageData.data;
        const dst = diffImg.data;
        const totalPx = w * h;

        for (let i = 0; i < totalPx; i++) {
            const idx = i * 4;
            const dR = Math.abs(srcS[idx] - srcO[idx]);
            const dG = Math.abs(srcS[idx + 1] - srcO[idx + 1]);
            const dB = Math.abs(srcS[idx + 2] - srcO[idx + 2]);

            if (dR > 0 || dG > 0 || dB > 0) {
                // 35x amplified color-coded channel visualization:
                let ampR = dR > 0 ? Math.min(255, dR * 40 + 55) : 0;
                let ampG = dG > 0 ? Math.min(255, dG * 40 + 55) : 0;
                let ampB = dB > 0 ? Math.min(255, dB * 40 + 55) : 0;

                // Cyan-blue glow boost if only blue is modified for human eye visibility
                if (ampR === 0 && ampG === 0 && ampB > 0) {
                    ampG = Math.round(ampB * 0.7);
                }

                dst[idx] = ampR;
                dst[idx + 1] = ampG;
                dst[idx + 2] = ampB;
                dst[idx + 3] = 255;
            } else {
                // Untouched carrier pixel: dimmed grayscale for context
                const gray = Math.round((0.299 * srcO[idx] + 0.587 * srcO[idx + 1] + 0.114 * srcO[idx + 2]) * 0.35);
                dst[idx] = gray;
                dst[idx + 1] = gray;
                dst[idx + 2] = gray;
                dst[idx + 3] = 255;
            }
        }

        ctx.putImageData(diffImg, 0, 0);
        return canvas.toDataURL('image/png');
    }

    function refreshSplitImages() {
        if (state.compareOrigFile && splitImgOrig) {
            const urlOrig = URL.createObjectURL(state.compareOrigFile);
            splitImgOrig.src = urlOrig;
            splitImgOrig.style.display = 'block';

            const imgO = new Image();
            imgO.onload = () => {
                compOffCanvasOri.width = imgO.naturalWidth;
                compOffCanvasOri.height = imgO.naturalHeight;
                compOffCtxOri.drawImage(imgO, 0, 0);
                compOriImageData = compOffCtxOri.getImageData(0, 0, imgO.naturalWidth, imgO.naturalHeight);
                if (compStegoImageData) {
                    state.compareRgbDeltaBase64 = generateRgbDeltaHeatmap();
                    updateSplitWipeView();
                }
            };
            imgO.src = urlOrig;
        }
        if (state.compareStegoFile && splitImgStego) {
            const urlStego = URL.createObjectURL(state.compareStegoFile);
            splitImgStego.src = urlStego;
            splitImgStego.style.display = 'block';

            const imgS = new Image();
            imgS.onload = () => {
                compOffCanvasStego.width = imgS.naturalWidth;
                compOffCanvasStego.height = imgS.naturalHeight;
                compOffCtxStego.drawImage(imgS, 0, 0);
                compStegoImageData = compOffCtxStego.getImageData(0, 0, imgS.naturalWidth, imgS.naturalHeight);
                if (compOriImageData) {
                    state.compareRgbDeltaBase64 = generateRgbDeltaHeatmap();
                    updateSplitWipeView();
                }
            };
            imgS.src = urlStego;
        }

        if (state.compareOrigFile && state.compareStegoFile) {
            if (splitPlaceholder) splitPlaceholder.style.display = 'none';
            if (splitDividerLine) splitDividerLine.style.display = 'block';
            if (splitBadgeLeft) splitBadgeLeft.style.display = 'flex';
            if (splitBadgeRight) splitBadgeRight.style.display = 'flex';

            const tipEl = document.getElementById('compare-format-mismatch-tip');
            if (tipEl) {
                const origExt = state.compareOrigFile.name.split('.').pop()?.toLowerCase();
                const stegoExt = state.compareStegoFile.name.split('.').pop()?.toLowerCase();
                if (origExt && stegoExt && origExt !== stegoExt && (origExt === 'jpg' || origExt === 'jpeg') && stegoExt === 'png') {
                    tipEl.style.display = 'block';
                } else {
                    tipEl.style.display = 'none';
                }
            }
        }

        updateSplitWipeView();
    }

    // ==================== Split-Screen Wipe View Mode Controller (RGB Delta Heatmap & Stego) ====================
    let currentSplitWipeMode = 'orig-vs-stego';

    function updateSplitWipeView() {
        const splitImgOrig = document.getElementById('split-img-orig');
        const splitImgStego = document.getElementById('split-img-stego');
        const splitImgDiff = document.getElementById('split-img-diff');
        const splitBadgeLeft = document.getElementById('split-badge-left');
        const splitBadgeRight = document.getElementById('split-badge-right');
        const splitLegend = document.getElementById('split-heatmap-legend');
        const splitPosReadout = document.getElementById('split-pos-readout');

        const origUrl = state.compareOrigFile ? URL.createObjectURL(state.compareOrigFile) : '';
        const stegoUrl = state.compareStegoFile ? URL.createObjectURL(state.compareStegoFile) : '';
        const rgbDeltaUrl = state.compareRgbDeltaBase64 || generateRgbDeltaHeatmap() || '';

        const val = parseFloat(splitRangeInput?.value || 50);
        const intVal = Math.round(val);

        if (currentSplitWipeMode === 'orig-vs-diff') {
            if (splitImgOrig && origUrl) {
                splitImgOrig.src = origUrl;
                splitImgOrig.style.display = 'block';
            }
            if (splitImgStego) splitImgStego.style.display = 'none';
            if (splitImgDiff) {
                const diffSrc = rgbDeltaUrl || state.compareRgbDeltaBase64 || state.compareDiffBase64;
                if (diffSrc) {
                    splitImgDiff.src = diffSrc;
                    splitImgDiff.style.display = 'block';
                } else {
                    splitImgDiff.style.display = 'none';
                }
            }
            if (splitBadgeLeft) {
                splitBadgeLeft.innerHTML = '<span class="badge-dot dot-orig"></span><span>🖼️ Left: Original Cover</span>';
            }
            if (splitBadgeRight) {
                splitBadgeRight.innerHTML = '<span class="badge-dot" style="background:#00ffe6;"></span><span>🌈 Right: RGB Delta Heatmap (35×)</span>';
            }
            if (splitLegend) splitLegend.style.display = 'flex';
            if (splitPosReadout) {
                splitPosReadout.innerHTML = `Split Position: <strong>${intVal}%</strong> (Original: ${intVal}% | RGB Delta: ${100 - intVal}%)`;
            }
        } else if (currentSplitWipeMode === 'stego-vs-diff') {
            if (splitImgOrig && stegoUrl) {
                splitImgOrig.src = stegoUrl;
                splitImgOrig.style.display = 'block';
            }
            if (splitImgStego) splitImgStego.style.display = 'none';
            if (splitImgDiff) {
                const diffSrc = rgbDeltaUrl || state.compareRgbDeltaBase64 || state.compareDiffBase64;
                if (diffSrc) {
                    splitImgDiff.src = diffSrc;
                    splitImgDiff.style.display = 'block';
                } else {
                    splitImgDiff.style.display = 'none';
                }
            }
            if (splitBadgeLeft) {
                splitBadgeLeft.innerHTML = '<span class="badge-dot dot-stego"></span><span>🔒 Left: Stego Carrier</span>';
            }
            if (splitBadgeRight) {
                splitBadgeRight.innerHTML = '<span class="badge-dot" style="background:#00ffe6;"></span><span>🌈 Right: RGB Delta Heatmap (35×)</span>';
            }
            if (splitLegend) splitLegend.style.display = 'flex';
            if (splitPosReadout) {
                splitPosReadout.innerHTML = `Split Position: <strong>${intVal}%</strong> (Stego: ${intVal}% | RGB Delta: ${100 - intVal}%)`;
            }
        } else {
            // Standard: orig-vs-stego
            if (splitImgOrig && origUrl) {
                splitImgOrig.src = origUrl;
                splitImgOrig.style.display = 'block';
            }
            if (splitImgStego && stegoUrl) {
                splitImgStego.src = stegoUrl;
                splitImgStego.style.display = 'block';
            }
            if (splitImgDiff) splitImgDiff.style.display = 'none';
            if (splitBadgeLeft) {
                splitBadgeLeft.innerHTML = '<span class="badge-dot dot-orig"></span><span>🖼️ Left: Original Cover</span>';
            }
            if (splitBadgeRight) {
                splitBadgeRight.innerHTML = '<span class="badge-dot dot-stego"></span><span>🔒 Right: Stego Carrier</span>';
            }
            if (splitLegend) splitLegend.style.display = 'none';
            if (splitPosReadout) {
                splitPosReadout.innerHTML = `Split Position: <strong>${intVal}%</strong> (Original: ${intVal}% | Stego: ${100 - intVal}%)`;
            }
        }
    }

    document.querySelectorAll('input[name="split-wipe-mode"]').forEach(radio => {
        radio.addEventListener('change', () => {
            currentSplitWipeMode = radio.value;
            if ((currentSplitWipeMode === 'orig-vs-diff' || currentSplitWipeMode === 'stego-vs-diff') && !state.compareRgbDeltaBase64) {
                state.compareRgbDeltaBase64 = generateRgbDeltaHeatmap();
                if (!state.compareRgbDeltaBase64 && state.compareOrigFile && state.compareStegoFile) {
                    showToast('🌈 Computing 35× RGB Delta Heatmap...', 'info');
                    document.getElementById('btn-run-compare')?.click();
                }
            }
            updateSplitWipeView();
        });
    });

    // Interactive Pixel Micro-Inspector on Split-Screen Container
    splitViewContainer?.addEventListener('mousemove', (e) => {
        if (!compOriImageData || !compStegoImageData || isDraggingSplit) return;
        const rect = splitViewContainer.getBoundingClientRect();
        if (rect.width <= 0 || rect.height <= 0) return;

        const contRatio = rect.width / rect.height;
        const imgRatio = compOriImageData.width / compOriImageData.height;
        let renderW, renderH, offsetX, offsetY;
        if (contRatio > imgRatio) {
            renderH = rect.height;
            renderW = rect.height * imgRatio;
            offsetX = (rect.width - renderW) / 2;
            offsetY = 0;
        } else {
            renderW = rect.width;
            renderH = rect.width / imgRatio;
            offsetX = 0;
            offsetY = (rect.height - renderH) / 2;
        }

        const clientX = e.clientX - rect.left;
        const clientY = e.clientY - rect.top;
        const relX = clientX - offsetX;
        const relY = clientY - offsetY;

        if (relX < 0 || relX >= renderW || relY < 0 || relY >= renderH) {
            if (compInspStatusBadge) {
                compInspStatusBadge.textContent = 'Outside Frame';
                compInspStatusBadge.className = 'badge';
            }
            return;
        }

        const x = Math.floor((relX / renderW) * compOriImageData.width);
        const y = Math.floor((relY / renderH) * compOriImageData.height);

        if (x < 0 || x >= compOriImageData.width || y < 0 || y >= compOriImageData.height) return;

        const idx = (y * compOriImageData.width + x) * 4;
        const rO = compOriImageData.data[idx];
        const gO = compOriImageData.data[idx + 1];
        const bO = compOriImageData.data[idx + 2];

        const rS = compStegoImageData.data[idx];
        const gS = compStegoImageData.data[idx + 1];
        const bS = compStegoImageData.data[idx + 2];

        const dR = rS - rO;
        const dG = gS - gO;
        const dB = bS - bO;
        const isModified = (dR !== 0 || dG !== 0 || dB !== 0);

        if (compInspCoords) compInspCoords.textContent = `(X: ${x}, Y: ${y})`;
        if (compInspRgbOri) compInspRgbOri.textContent = `R: ${rO} | G: ${gO} | B: ${bO}`;
        if (compSwatchOri) compSwatchOri.style.background = `rgb(${rO}, ${gO}, ${bO})`;

        if (compInspRgbStego) compInspRgbStego.textContent = `R: ${rS} | G: ${gS} | B: ${bS}`;
        if (compSwatchStego) compSwatchStego.style.background = `rgb(${rS}, ${gS}, ${bS})`;

        if (compInspDelta) {
            const signR = dR > 0 ? `+${dR}` : `${dR}`;
            const signG = dG > 0 ? `+${dG}` : `${dG}`;
            const signB = dB > 0 ? `+${dB}` : `${dB}`;
            compInspDelta.innerHTML = `<span style="color: ${dR !== 0 ? '#ef4444' : 'var(--text-dim)'}">🔴 ΔR: ${signR}</span> | <span style="color: ${dG !== 0 ? '#10b981' : 'var(--text-dim)'}">🟢 ΔG: ${signG}</span> | <span style="color: ${dB !== 0 ? '#00ffe6' : 'var(--text-dim)'}">🔵 ΔB: ${signB}</span>`;
        }

        if (compInspDeltaBadge) {
            if (isModified) {
                let mods = [];
                if (dR !== 0) mods.push('R');
                if (dG !== 0) mods.push('G');
                if (dB !== 0) mods.push('B');
                compInspDeltaBadge.textContent = `Modified [${mods.join('+')}]`;
                compInspDeltaBadge.className = 'badge badge-warning';
            } else {
                compInspDeltaBadge.textContent = '0-Mod (Clean)';
                compInspDeltaBadge.className = 'badge badge-success';
            }
        }

        if (compInspStatusBadge) {
            compInspStatusBadge.textContent = isModified ? 'Modified Pixel' : 'Pixel Match';
            compInspStatusBadge.className = isModified ? 'badge badge-warning' : 'badge badge-success';
        }
    });

    splitViewContainer?.addEventListener('mouseleave', () => {
        if (compInspCoords) compInspCoords.textContent = '(Move cursor over split comparator image)';
        if (compInspStatusBadge) {
            compInspStatusBadge.textContent = 'Awaiting Hover';
            compInspStatusBadge.className = 'badge';
        }
    });

    // Quick-Load Buttons in Tab 3
    btnCompareLoadKarls?.addEventListener('click', () => {
        if (!state.embedFile || !state.lastStegoBlob) {
            showToast('No recent KARLS stego found. Embed secret in Tab 1 first!', 'warning');
            return;
        }
        state.compareOrigFile = state.embedFile;
        state.compareStegoFile = new File([state.lastStegoBlob], state.lastStegoFileName || 'karls_stego.png', { type: state.lastStegoBlob.type || 'image/png' });
        document.getElementById('compare-orig-filename').textContent = state.compareOrigFile.name;
        document.getElementById('compare-stego-filename').textContent = state.compareStegoFile.name;

        const karlsMode = state.lastEmbeddedRoiMode || 'auto';
        const radio = document.querySelector(`input[name="compare-roi-mode"][value="${karlsMode}"]`);
        if (radio) radio.checked = true;

        refreshSplitImages();
        btnRunCompare?.click();
        showToast('🛡️ Loaded latest KARLS Cover & Stego!', 'success');
    });

    function updateSplitSlider(val) {
        val = Math.max(0, Math.min(100, parseFloat(val) || 0));
        if (splitViewContainer) {
            splitViewContainer.style.setProperty('--split-pos', `${val}%`);
        }
        if (splitRangeInput && Math.abs(parseFloat(splitRangeInput.value) - val) > 0.1) {
            splitRangeInput.value = val;
        }
        if (splitPosReadout) {
            const intVal = Math.round(val);
            if (currentSplitWipeMode === 'orig-vs-diff') {
                splitPosReadout.innerHTML = `Split Position: <strong>${intVal}%</strong> (Original: ${intVal}% | RGB Delta: ${100 - intVal}%)`;
            } else if (currentSplitWipeMode === 'stego-vs-diff') {
                splitPosReadout.innerHTML = `Split Position: <strong>${intVal}%</strong> (Stego: ${intVal}% | RGB Delta: ${100 - intVal}%)`;
            } else {
                splitPosReadout.innerHTML = `Split Position: <strong>${intVal}%</strong> (Original: ${intVal}% | Stego: ${100 - intVal}%)`;
            }
        }
        if (splitBadgeLeft) splitBadgeLeft.style.opacity = val < 16 ? '0.2' : '1';
        if (splitBadgeRight) splitBadgeRight.style.opacity = val > 84 ? '0.2' : '1';

        splitPresetBtns.forEach(btn => {
            const pVal = parseFloat(btn.dataset.split);
            btn.classList.toggle('active', Math.abs(pVal - val) < 2.5);
        });
    }

    splitRangeInput?.addEventListener('input', (e) => {
        updateSplitSlider(e.target.value);
    });

    let isDraggingSplit = false;
    function handleSplitPointer(e) {
        if (!splitViewContainer) return;
        const rect = splitViewContainer.getBoundingClientRect();
        if (rect.width <= 0) return;
        const pct = Math.max(0, Math.min(100, ((e.clientX - rect.left) / rect.width) * 100));
        updateSplitSlider(pct);
    }

    splitViewContainer?.addEventListener('pointerdown', (e) => {
        if (e.button !== 0) return;
        isDraggingSplit = true;
        try { splitViewContainer.setPointerCapture(e.pointerId); } catch (_) { }
        handleSplitPointer(e);
    });

    splitViewContainer?.addEventListener('pointermove', (e) => {
        if (isDraggingSplit) {
            handleSplitPointer(e);
        }
    });

    const stopSplitDrag = (e) => {
        if (isDraggingSplit) {
            isDraggingSplit = false;
            try { splitViewContainer.releasePointerCapture(e.pointerId); } catch (_) { }
        }
    };
    splitViewContainer?.addEventListener('pointerup', stopSplitDrag);
    splitViewContainer?.addEventListener('pointercancel', stopSplitDrag);

    splitPresetBtns.forEach(btn => {
        btn.addEventListener('click', () => {
            const val = parseFloat(btn.dataset.split);
            updateSplitSlider(val);
        });
    });

    compareOrigDropzone?.addEventListener('click', () => compareOrigInput.click());
    compareOrigInput?.addEventListener('change', () => {
        if (compareOrigInput.files.length) {
            state.compareOrigFile = compareOrigInput.files[0];
            document.getElementById('compare-orig-filename').textContent = state.compareOrigFile.name;
            refreshSplitImages();
        }
    });

    compareStegoDropzone?.addEventListener('click', () => compareStegoInput.click());
    compareStegoInput?.addEventListener('change', () => {
        if (compareStegoInput.files.length) {
            state.compareStegoFile = compareStegoInput.files[0];
            document.getElementById('compare-stego-filename').textContent = state.compareStegoFile.name;
            refreshSplitImages();
        }
    });

    // Support drag and drop on dropzones
    [compareOrigDropzone, compareStegoDropzone].forEach((dz, idx) => {
        if (!dz) return;
        ['dragenter', 'dragover'].forEach(ev => {
            dz.addEventListener(ev, (e) => {
                e.preventDefault();
                e.stopPropagation();
                dz.classList.add('drag-active');
            });
        });
        ['dragleave', 'drop'].forEach(ev => {
            dz.addEventListener(ev, (e) => {
                e.preventDefault();
                e.stopPropagation();
                dz.classList.remove('drag-active');
            });
        });
        dz.addEventListener('drop', (e) => {
            if (e.dataTransfer.files?.length) {
                const file = e.dataTransfer.files[0];
                if (idx === 0) {
                    state.compareOrigFile = file;
                    document.getElementById('compare-orig-filename').textContent = file.name;
                } else {
                    state.compareStegoFile = file;
                    document.getElementById('compare-stego-filename').textContent = file.name;
                }
                refreshSplitImages();
            }
        });
    });

    btnRunCompare?.addEventListener('click', async () => {
        if (!state.compareOrigFile || !state.compareStegoFile) {
            showToast('Please upload both Original and Stego images.', 'error');
            return;
        }

        refreshSplitImages();

        btnRunCompare.disabled = true;
        btnRunCompare.textContent = '⏳ Calculating...';

        const formData = new FormData();
        formData.append('originalFile', state.compareOrigFile);
        formData.append('stegoFile', state.compareStegoFile);
        const selectedRadio = document.querySelector('input[name="compare-roi-mode"]:checked')?.value;
        const mode = (selectedRadio && selectedRadio !== 'auto') ? selectedRadio : (state.compareRoiMode || 'auto');
        if (mode) {
            formData.append('roiMode', mode);
        }

        try {
            const res = await fetch('/api/stego/compare', {
                method: 'POST',
                body: formData
            });
            const data = await res.json();
            if (data.success) {
                document.getElementById('metric-psnr').textContent = `${data.psnr} dB`;
                document.getElementById('metric-mse').textContent = `${data.mse}`;
                let modText = `${data.modifiedPixels.toLocaleString()} (${data.modifiedPercent}%)`;
                if (data.borderPixels) {
                    modText = `${data.modifiedPixels.toLocaleString()} (${data.modifiedPercent}%) — Border: ${data.borderPixels}, Core: ${data.corePixels}`;
                }
                document.getElementById('metric-modified-pixels').textContent = modText;

                let quality = "A+ (Invisible)";
                if (data.psnr < 30) quality = "C (Noticeable Degradation)";
                else if (data.psnr < 40) quality = "B (Slightly Degraded)";
                else if (data.psnr >= 999) quality = "Identical (No Payload)";

                document.getElementById('metric-quality').textContent = quality;

                // Update Channel Perturbation Breakdown
                const compStatR = document.getElementById('comp-stat-r');
                const compStatG = document.getElementById('comp-stat-g');
                const compStatB = document.getElementById('comp-stat-b');
                if (compStatR && data.modifiedR !== undefined) {
                    compStatR.textContent = `🔴 R: ${data.modifiedR.toLocaleString()} px (Max ±${data.maxDeltaR})`;
                }
                if (compStatG && data.modifiedG !== undefined) {
                    compStatG.textContent = `🟢 G: ${data.modifiedG.toLocaleString()} px (Max ±${data.maxDeltaG})`;
                }
                if (compStatB && data.modifiedB !== undefined) {
                    compStatB.textContent = `🔵 B: ${data.modifiedB.toLocaleString()} px (Max ±${data.maxDeltaB})`;
                }

                const diffImg = document.getElementById('compare-diff-img');
                const placeholder = document.getElementById('diff-placeholder');
                const legKarls = document.getElementById('compare-diff-legend-karls');

                if (data.diffImageBase64) {
                    diffImg.src = data.diffImageBase64;
                    diffImg.style.display = 'block';
                    placeholder.style.display = 'none';
                    state.compareDiffBase64 = data.diffImageBase64;
                }

                if (data.channelDiffBase64) {
                    state.compareRgbDeltaBase64 = data.channelDiffBase64;
                } else {
                    state.compareRgbDeltaBase64 = generateRgbDeltaHeatmap();
                }

                updateSplitWipeView();

                if (legKarls) {
                    legKarls.style.display = 'flex';
                }

                showToast('Quality metrics computed successfully!', 'success');
            } else {
                showToast(data.errorMessage || 'Comparison failed.', 'error');
            }
        } catch (e) {
            showToast('Error: ' + e.message, 'error');
        } finally {
            btnRunCompare.disabled = false;
            btnRunCompare.textContent = '⚡ Calculate Metrics';
        }
    });

    // Auto re-calculate when switching Visualizer ROI Mode if images are loaded
    document.querySelectorAll('input[name="compare-roi-mode"]').forEach(radio => {
        radio.addEventListener('change', () => {
            if (state.compareOrigFile && state.compareStegoFile) {
                btnRunCompare.click();
            }
        });
    });

    // ==================== VIDEO FORENSIC STUDIO LOGIC ====================
    let loadedUsersList = [];

    async function loadRegisteredRecipients() {
        try {
            const res = await fetch('/api/auth/users');
            if (res.ok) {
                const data = await res.json();
                if (data.success && data.users && data.users.length > 0) {
                    loadedUsersList = data.users;
                    return;
                }
            }
        } catch (e) {
            console.error('Failed to load registered users:', e);
        }

        loadedUsersList = [
            { userId: '10001', username: 'Admin User', email: 'admin@karls.io', role: 'Admin', department: 'Security & Compliance' },
            { userId: '10002', username: 'Sarah Connor', email: 'manager@karls.io', role: 'Manager', department: 'Content Distribution' },
            { userId: '10003', username: 'John Doe', email: 'employee@karls.io', role: 'Employee', department: 'Media Operations' },
            { userId: '10004', username: 'Netflix Distribution', email: 'distributor@netflix.com', role: 'Distributor', department: 'Global OTT Partners' }
        ];
    }

    function renderRecipientsTable() {
        // Recipient distribution table tab removed
    }

    // ==================== ADMIN EXCLUSIVE ACCOUNT DIRECTORY MANAGEMENT ====================
    const adminUserModal = document.getElementById('admin-user-manager-modal');
    const adminEditModal = document.getElementById('admin-edit-user-modal');
    const btnOpenAdminManager = document.getElementById('btn-open-admin-user-manager');
    const btnCloseAdminModal = document.getElementById('btn-close-admin-modal');
    const btnCloseAdminModalFooter = document.getElementById('btn-close-admin-modal-footer');
    const btnCloseEditModal = document.getElementById('btn-close-edit-modal');
    const btnCancelEditUser = document.getElementById('btn-cancel-edit-user');
    const formAdminEditUser = document.getElementById('form-admin-edit-user');

    async function ensureAdminAccess(onSuccess) {
        if (state.currentUser && state.currentUser.role === 'Admin') {
            if (typeof onSuccess === 'function') await onSuccess();
            return;
        }

        const wantSwitch = confirm(
            "👑 Admin Clearance Required (需要管理员权限):\n\n" +
            "Only System Administrator has clearance to edit and manage account information.\n" +
            "该功能为系统管理员专有窗口，用于查看、修改或删除系统账户信息。\n\n" +
            "Click [OK] to automatically sign in as Administrator (Dr. Alice Smith / admin@karls.io) and proceed.\n" +
            "点击【确定】将立即自动切换为 Admin 管理员并打开编辑窗口。"
        );

        if (wantSwitch) {
            await quickLoginAsAdmin(onSuccess);
        }
    }

    async function quickLoginAsAdmin(onSuccess) {
        try {
            showToast('Authenticating as Administrator...', 'info');
            const res = await fetch('/api/auth/login', {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ email: 'admin@karls.io', password: 'AdminPass123!' })
            });
            const data = await res.json();
            if (data.success && data.user) {
                state.currentUser = data.user;
                state.token = data.token;
                localStorage.setItem('karls_auth_token', data.token);
                updateAuthUI();
                showToast(`👑 Switched to Administrator: ${data.user.username}`, 'success');
                if (typeof onSuccess === 'function') {
                    await onSuccess();
                }
            } else {
                showToast(data.message || 'Failed to switch to Admin account', 'error');
            }
        } catch (err) {
            console.error(err);
            showToast('Error signing in as Admin: ' + err.message, 'error');
        }
    }

    async function openAdminUserManagerModal() {
        if (!state.currentUser || state.currentUser.role !== 'Admin') {
            await ensureAdminAccess(openAdminUserManagerModal);
            return;
        }

        if (adminUserModal) adminUserModal.style.display = 'flex';
        await renderAdminUserDirectoryTable();
    }

    async function renderAdminUserDirectoryTable() {
        const tbody = document.getElementById('admin-user-table-body');
        if (!tbody) return;
        tbody.innerHTML = '<tr><td colspan="5" style="text-align:center; padding: 20px; color: var(--text-secondary);">⏳ Loading directory records...</td></tr>';

        try {
            const res = await fetch('/api/auth/users');
            if (res.ok) {
                const data = await res.json();
                if (data.success && data.users) {
                    loadedUsersList = data.users;
                    tbody.innerHTML = '';
                    data.users.forEach(u => {
                        const tr = document.createElement('tr');
                        tr.style.borderBottom = '1px solid var(--border-color)';
                        const roleColor = u.role === 'Admin' ? '#f87171' : (u.role === 'Manager' ? '#fbbf24' : (u.role === 'Distributor' ? '#60a5fa' : '#34d399'));
                        tr.innerHTML = `
                            <td style="padding: 10px 12px; font-family: var(--font-mono); font-weight: 600; color: #a5b4fc;">${escapeHtml(u.userId)}</td>
                            <td style="padding: 10px 12px;">
                                <div style="font-weight: 600; color: var(--text-primary);">${escapeHtml(u.username)}</div>
                                <div style="font-size: 0.74rem; color: var(--text-secondary);">${escapeHtml(u.email)}</div>
                            </td>
                            <td style="padding: 10px 12px;">
                                <span class="badge" style="font-size: 0.72rem; color: ${roleColor}; border-color: ${roleColor};">${escapeHtml(u.role)}</span>
                            </td>
                            <td style="padding: 10px 12px; color: var(--text-secondary); font-size: 0.8rem;">${escapeHtml(u.department)}</td>
                            <td style="padding: 10px 12px; text-align: center;">
                                <button type="button" class="btn btn-sm btn-primary btn-admin-modal-edit" data-user-id="${escapeHtml(u.userId)}" style="padding: 3px 8px; font-size: 0.72rem;" title="Edit Account Information">✏️ Edit</button>
                                ${u.userId !== '10001' ? `
                                <button type="button" class="btn btn-sm btn-outline btn-admin-modal-delete" data-user-id="${escapeHtml(u.userId)}" style="padding: 3px 7px; font-size: 0.72rem; color: #f87171; border-color: rgba(239,68,68,0.4); margin-left: 4px;" title="Delete User">🗑️</button>
                                ` : ''}
                            </td>
                        `;
                        tbody.appendChild(tr);
                    });

                    tbody.querySelectorAll('.btn-admin-modal-edit').forEach(btn => {
                        btn.addEventListener('click', () => {
                            const uid = btn.dataset.userId;
                            openEditUserModal(uid);
                        });
                    });

                    tbody.querySelectorAll('.btn-admin-modal-delete').forEach(btn => {
                        btn.addEventListener('click', async () => {
                            const uid = btn.dataset.userId;
                            await deleteUserRecord(uid);
                        });
                    });
                }
            }
        } catch (e) {
            tbody.innerHTML = `<tr><td colspan="5" style="text-align:center; padding: 20px; color: #f87171;">Failed to load accounts: ${e.message}</td></tr>`;
        }
    }

    function openEditUserModal(userId) {
        if (!state.currentUser || state.currentUser.role !== 'Admin') {
            ensureAdminAccess(() => openEditUserModal(userId));
            return;
        }

        const user = loadedUsersList.find(u => u.userId === userId);
        if (!user) {
            showToast(`User ID ${userId} was not found in directory.`, 'error');
            return;
        }

        document.getElementById('edit-user-id').value = user.userId;
        document.getElementById('edit-user-name').value = user.username;
        document.getElementById('edit-user-email').value = user.email;
        document.getElementById('edit-user-role').value = user.role;
        document.getElementById('edit-user-department').value = user.department;
        document.getElementById('edit-user-password').value = '';
        const errBox = document.getElementById('edit-user-error-box');
        if (errBox) errBox.style.display = 'none';

        if (adminEditModal) adminEditModal.style.display = 'flex';
    }

    async function deleteUserRecord(userId) {
        if (!confirm(`Are you sure you want to delete user ID ${userId}? This cannot be undone.`)) return;

        try {
            const res = await fetch('/api/auth/delete-user', {
                method: 'POST',
                headers: {
                    'Content-Type': 'application/json',
                    'Authorization': `Bearer ${state.token}`
                },
                body: JSON.stringify({ userId })
            });
            const data = await res.json();
            if (data.success) {
                showToast(`✅ ${data.message || 'User deleted successfully.'}`, 'success');
                await loadRegisteredRecipients();
                await renderAdminUserDirectoryTable();
            } else {
                showToast(data.message || 'Delete operation failed.', 'error');
            }
        } catch (e) {
            showToast('Delete error: ' + e.message, 'error');
        }
    }

    btnOpenAdminManager?.addEventListener('click', () => {
        ensureAdminAccess(openAdminUserManagerModal);
    });

    document.getElementById('btn-header-admin-manage')?.addEventListener('click', () => {
        ensureAdminAccess(openAdminUserManagerModal);
    });

    document.getElementById('btn-auth-open-admin-manager')?.addEventListener('click', () => {
        if (authModal) authModal.style.display = 'none';
        ensureAdminAccess(openAdminUserManagerModal);
    });

    document.getElementById('btn-admin-modal-create-user')?.addEventListener('click', () => {
        if (adminUserModal) adminUserModal.style.display = 'none';
        openAuthModal('signup');
    });

    btnCloseAdminModal?.addEventListener('click', () => {
        if (adminUserModal) adminUserModal.style.display = 'none';
    });
    btnCloseAdminModalFooter?.addEventListener('click', () => {
        if (adminUserModal) adminUserModal.style.display = 'none';
    });
    btnCloseEditModal?.addEventListener('click', () => {
        if (adminEditModal) adminEditModal.style.display = 'none';
    });
    btnCancelEditUser?.addEventListener('click', () => {
        if (adminEditModal) adminEditModal.style.display = 'none';
    });

    // Close admin modals on background click
    adminUserModal?.addEventListener('click', (e) => {
        if (e.target === adminUserModal) adminUserModal.style.display = 'none';
    });
    adminEditModal?.addEventListener('click', (e) => {
        if (e.target === adminEditModal) adminEditModal.style.display = 'none';
    });

    formAdminEditUser?.addEventListener('submit', async (e) => {
        e.preventDefault();
        const userId = document.getElementById('edit-user-id').value;
        const username = document.getElementById('edit-user-name').value.trim();
        const email = document.getElementById('edit-user-email').value.trim();
        const role = document.getElementById('edit-user-role').value;
        const department = document.getElementById('edit-user-department').value.trim();
        const newPassword = document.getElementById('edit-user-password').value;
        const errBox = document.getElementById('edit-user-error-box');
        const saveBtn = document.getElementById('btn-save-edit-user');

        if (errBox) errBox.style.display = 'none';
        if (saveBtn) { saveBtn.disabled = true; saveBtn.textContent = '⏳ Saving...'; }

        try {
            const res = await fetch('/api/auth/update-user', {
                method: 'POST',
                headers: {
                    'Content-Type': 'application/json',
                    'Authorization': `Bearer ${state.token}`
                },
                body: JSON.stringify({
                    userId,
                    username,
                    email,
                    role,
                    department,
                    newPassword: newPassword || null
                })
            });
            const data = await res.json();
            if (data.success) {
                showToast(`✅ ${data.message || 'Account updated successfully!'}`, 'success');
                if (adminEditModal) adminEditModal.style.display = 'none';

                // If Admin edited their own active account, update local state
                if (state.currentUser && state.currentUser.userId === userId) {
                    state.currentUser.username = username;
                    state.currentUser.email = email;
                    state.currentUser.role = role;
                    state.currentUser.department = department;
                    updateAuthUI();
                }

                await loadRegisteredRecipients();
                if (adminUserModal && adminUserModal.style.display === 'flex') {
                    await renderAdminUserDirectoryTable();
                }
            } else {
                const msg = data.message || 'Failed to update account.';
                if (errBox) { errBox.textContent = msg; errBox.style.display = 'block'; }
                showToast(msg, 'error');
            }
        } catch (e) {
            const msg = 'Network error saving account: ' + e.message;
            if (errBox) { errBox.textContent = msg; errBox.style.display = 'block'; }
            showToast(msg, 'error');
        } finally {
            if (saveBtn) { saveBtn.disabled = false; saveBtn.textContent = '💾 Save Changes'; }
        }
    });

    loadRegisteredRecipients();

    // Utilities
    function dataUrlToBlob(dataUrl) {
        if (!dataUrl || typeof dataUrl !== 'string') return null;
        try {
            const arr = dataUrl.split(',');
            const mimeMatch = arr[0].match(/:(.*?);/);
            const mime = mimeMatch ? mimeMatch[1] : 'image/png';
            const bstr = atob(arr[1]);
            let n = bstr.length;
            const u8arr = new Uint8Array(n);
            while (n--) {
                u8arr[n] = bstr.charCodeAt(n);
            }
            return new Blob([u8arr], { type: mime });
        } catch (e) {
            console.error('Failed to convert dataUrl to Blob:', e);
            return null;
        }
    }

    function triggerDownload(source, filename) {
        if (!source) {
            showToast('No file data available for download.', 'error');
            return;
        }

        let blobUrl = null;
        let needRevoke = false;

        if (source instanceof Blob) {
            blobUrl = URL.createObjectURL(source);
            needRevoke = true;
        } else if (typeof source === 'string' && source.startsWith('data:')) {
            const blob = dataUrlToBlob(source);
            if (blob) {
                blobUrl = URL.createObjectURL(blob);
                needRevoke = true;
            } else {
                blobUrl = source;
            }
        } else if (typeof source === 'string') {
            blobUrl = source;
        } else {
            return;
        }

        const a = document.createElement('a');
        a.style.display = 'none';
        a.href = blobUrl;
        a.download = filename || 'download.png';
        document.body.appendChild(a);
        a.click();

        setTimeout(() => {
            if (a.parentNode) {
                a.parentNode.removeChild(a);
            }
            if (needRevoke && blobUrl && blobUrl.startsWith('blob:')) {
                URL.revokeObjectURL(blobUrl);
            }
        }, 500);

        showToast(`Downloading '${filename || 'file'}'...`, 'success');
    }

    function formatBytes(bytes, decimals = 2) {
        if (bytes === 0) return '0 Bytes';
        const k = 1024;
        const dm = decimals < 0 ? 0 : decimals;
        const sizes = ['Bytes', 'KB', 'MB', 'GB'];
        const i = Math.floor(Math.log(bytes) / Math.log(k));
        return parseFloat((bytes / Math.pow(k, i)).toFixed(dm)) + ' ' + sizes[i];
    }

    // ==================== VIDEO VISUAL QUALITY & BIT DIFFERENCE ANALYSIS ====================
    const vcompareOrigDropzone = document.getElementById('vcompare-orig-dropzone');
    const vcompareOrigInput = document.getElementById('vcompare-orig-input');
    const vcompareStegoDropzone = document.getElementById('vcompare-stego-dropzone');
    const vcompareStegoInput = document.getElementById('vcompare-stego-input');
    const btnRunVCompare = document.getElementById('btn-run-vcompare');
    const btnLoadLastVCompare = document.getElementById('btn-load-last-vcompare');

    const vcompareFrameSlider = document.getElementById('vcompare-frame-slider');
    const btnVFramePrev = document.getElementById('btn-vframe-prev');
    const btnVFrameNext = document.getElementById('btn-vframe-next');
    const btnVFramePlay = document.getElementById('btn-vframe-play');
    const btnVFrameJumpWatermark = document.getElementById('btn-vframe-jump-watermark');

    // Video Comparison View Mode Switcher (Side-by-Side vs Pure Heatmap)
    const btnVCompareModeSide = document.getElementById('btn-vcompare-mode-side');
    const btnVCompareModeDiff = document.getElementById('btn-vcompare-mode-diff');
    const vcompareViewSide = document.getElementById('vcompare-view-side');
    const vcompareViewDiff = document.getElementById('vcompare-view-diff');

    function switchVCompareView(mode) {
        if (mode === 'side') {
            btnVCompareModeSide?.classList.add('active');
            btnVCompareModeDiff?.classList.remove('active');
            if (vcompareViewSide) vcompareViewSide.style.display = 'grid';
            if (vcompareViewDiff) vcompareViewDiff.style.display = 'none';
        } else {
            btnVCompareModeSide?.classList.remove('active');
            btnVCompareModeDiff?.classList.add('active');
            if (vcompareViewSide) vcompareViewSide.style.display = 'none';
            if (vcompareViewDiff) vcompareViewDiff.style.display = 'block';
        }
    }

    btnVCompareModeSide?.addEventListener('click', () => switchVCompareView('side'));
    btnVCompareModeDiff?.addEventListener('click', () => switchVCompareView('diff'));

    vcompareOrigDropzone?.addEventListener('click', () => vcompareOrigInput?.click());
    vcompareOrigInput?.addEventListener('change', () => {
        if (vcompareOrigInput.files.length) {
            state.vcompareOrigFile = vcompareOrigInput.files[0];
            document.getElementById('vcompare-orig-filename').textContent = state.vcompareOrigFile.name;
        }
    });

    vcompareStegoDropzone?.addEventListener('click', () => vcompareStegoInput?.click());
    vcompareStegoInput?.addEventListener('change', () => {
        if (vcompareStegoInput.files.length) {
            state.vcompareStegoFile = vcompareStegoInput.files[0];
            document.getElementById('vcompare-stego-filename').textContent = state.vcompareStegoFile.name;
        }
    });

    btnLoadLastVCompare?.addEventListener('click', () => {
        if (state.vdrmFile && state.vdrmLastResultBlob) {
            state.vcompareOrigFile = state.vdrmFile;
            state.vcompareStegoFile = new File([state.vdrmLastResultBlob], state.vdrmLastResultName || 'stego_video.avi', { type: 'video/avi' });
            document.getElementById('vcompare-orig-filename').textContent = state.vcompareOrigFile.name;
            document.getElementById('vcompare-stego-filename').textContent = state.vcompareStegoFile.name;
            showToast('Loaded Master & Stego Video from DRM Studio!', 'success');
            btnRunVCompare?.click();
        } else {
            showToast('No recently generated stego video found. Please select video files manually.', 'info');
        }
    });

    btnRunVCompare?.addEventListener('click', async () => {
        if (!state.vcompareOrigFile || !state.vcompareStegoFile) {
            showToast('Please upload both Original Master Video and Stego Video.', 'error');
            return;
        }

        btnRunVCompare.disabled = true;
        btnRunVCompare.textContent = '⏳ Analyzing Video Frames & Bit Planes...';

        const formData = new FormData();
        formData.append('originalVideo', state.vcompareOrigFile);
        formData.append('stegoVideo', state.vcompareStegoFile);

        try {
            const res = await fetch('/api/videoforensic/compare-video', {
                method: 'POST',
                body: formData
            });

            const data = await res.json();
            if (data.success) {
                document.getElementById('vmetric-psnr').textContent = `${data.avgPsnr} dB`;
                document.getElementById('vmetric-mse').textContent = `${data.avgMse}`;
                document.getElementById('vmetric-modified-bits').textContent = `${data.totalModifiedBits.toLocaleString()} bits (${data.modifiedPercent}%)`;
                document.getElementById('vmetric-quality').textContent = data.qualityGrade;

                state.vcompareFramesData = data.frames || [];
                state.vcompareCurrentFrameIdx = 0;

                if (state.vcompareFramesData.length > 0) {
                    const nav = document.getElementById('vcompare-frame-navigator');
                    if (nav) nav.style.display = 'block';

                    vcompareFrameSlider.min = 0;
                    vcompareFrameSlider.max = state.vcompareFramesData.length - 1;
                    vcompareFrameSlider.value = 0;
                    document.getElementById('vcompare-slider-min').textContent = 'Frame 0';
                    document.getElementById('vcompare-slider-max').textContent = `Frame ${state.vcompareFramesData.length - 1} (${state.vcompareFramesData.length} frames total)`;

                    renderVCompareFrame(0);
                    showToast(`Comparison complete! Analyzed ${data.totalFrames} frames across video.`, 'success');
                } else {
                    showToast('Analysis completed, but no frame metrics were returned.', 'info');
                }
            } else {
                showToast(data.errorMessage || 'Video comparison failed.', 'error');
            }
        } catch (e) {
            showToast('Video comparison network error: ' + e.message, 'error');
        } finally {
            btnRunVCompare.disabled = false;
            btnRunVCompare.textContent = '⚡ Calculate Video Metrics & Difference';
        }
    });

    function renderVCompareFrame(idx) {
        if (!state.vcompareFramesData || state.vcompareFramesData.length === 0) return;
        idx = Math.max(0, Math.min(state.vcompareFramesData.length - 1, idx));
        state.vcompareCurrentFrameIdx = idx;
        vcompareFrameSlider.value = idx;

        const f = state.vcompareFramesData[idx];
        if (!f) return;

        // Frame status & badges
        document.getElementById('vcompare-frame-badge').textContent = `Frame ${f.frameIndex} (${f.timestampSec.toFixed(2)}s)`;
        const wmBadge = document.getElementById('vcompare-watermark-badge');
        if (wmBadge) {
            if (f.hasWatermark) {
                wmBadge.style.display = 'inline-flex';
                wmBadge.style.background = 'rgba(14,165,233,0.15)';
                wmBadge.style.color = '#0ea5e9';
                wmBadge.style.borderColor = 'rgba(14,165,233,0.3)';
                wmBadge.textContent = `🔒 Watermark Injected (+${f.modifiedBits.toLocaleString()} bits changed)`;
            } else {
                wmBadge.style.display = 'inline-flex';
                wmBadge.style.background = 'rgba(148,163,184,0.12)';
                wmBadge.style.color = 'var(--text-muted)';
                wmBadge.style.borderColor = 'rgba(148,163,184,0.25)';
                wmBadge.textContent = '🌐 Unmodified Frame (0 bits changed)';
            }
        }

        // Summary details
        document.getElementById('vcompare-curr-psnr').textContent = `${f.psnr} dB`;
        document.getElementById('vcompare-curr-bits').textContent = `${f.modifiedBits.toLocaleString()} bits (${f.modifiedPixels.toLocaleString()} px)`;
        document.getElementById('vcompare-curr-rbits').textContent = `${f.rBitsChanged}`;
        document.getElementById('vcompare-curr-gbits').textContent = `${f.gBitsChanged}`;
        document.getElementById('vcompare-curr-bbits').textContent = `${f.bBitsChanged}`;

        // Viewports
        const origImg = document.getElementById('vcompare-orig-img');
        const origPh = document.getElementById('vcompare-orig-ph');
        const stegoImg = document.getElementById('vcompare-stego-img');
        const stegoPh = document.getElementById('vcompare-stego-ph');
        const diffImg = document.getElementById('vcompare-diff-img');
        const diffPh = document.getElementById('vcompare-diff-ph');

        if (f.origFrameBase64) {
            origImg.src = f.origFrameBase64;
            origImg.style.display = 'block';
            origPh.style.display = 'none';
        }
        if (f.stegoFrameBase64) {
            stegoImg.src = f.stegoFrameBase64;
            stegoImg.style.display = 'block';
            stegoPh.style.display = 'none';
        }
        if (f.diffHeatmapBase64) {
            diffImg.src = f.diffHeatmapBase64;
            diffImg.style.display = 'block';
            diffPh.style.display = 'none';
        } else if (!f.hasWatermark) {
            // Unchanged frame placeholder or reuse
            if (f.origFrameBase64) {
                diffImg.src = f.origFrameBase64;
                diffImg.style.display = 'block';
                diffPh.style.display = 'none';
            }
        }

        syncVCompareImageData(f);
    }

    vcompareFrameSlider?.addEventListener('input', () => {
        renderVCompareFrame(parseInt(vcompareFrameSlider.value, 10));
    });

    btnVFramePrev?.addEventListener('click', () => {
        renderVCompareFrame(state.vcompareCurrentFrameIdx - 1);
    });

    btnVFrameNext?.addEventListener('click', () => {
        renderVCompareFrame(state.vcompareCurrentFrameIdx + 1);
    });

    btnVFrameJumpWatermark?.addEventListener('click', () => {
        if (!state.vcompareFramesData || state.vcompareFramesData.length === 0) return;
        const curr = state.vcompareCurrentFrameIdx;
        let nextWatermarkIdx = -1;
        for (let i = curr + 1; i < state.vcompareFramesData.length; i++) {
            if (state.vcompareFramesData[i].hasWatermark) {
                nextWatermarkIdx = i;
                break;
            }
        }
        if (nextWatermarkIdx === -1) {
            for (let i = 0; i <= curr; i++) {
                if (state.vcompareFramesData[i].hasWatermark) {
                    nextWatermarkIdx = i;
                    break;
                }
            }
        }
        if (nextWatermarkIdx !== -1) {
            renderVCompareFrame(nextWatermarkIdx);
            showToast(`Jumped to Watermarked Frame #${nextWatermarkIdx}!`, 'info');
        } else {
            showToast('No watermarked frames detected in this video.', 'info');
        }
    });

    btnVFramePlay?.addEventListener('click', () => {
        if (state.vcomparePlayTimer) {
            clearInterval(state.vcomparePlayTimer);
            state.vcomparePlayTimer = null;
            btnVFramePlay.textContent = '▶️ Play';
        } else {
            if (!state.vcompareFramesData || state.vcompareFramesData.length === 0) return;
            btnVFramePlay.textContent = '⏸️ Pause';
            state.vcomparePlayTimer = setInterval(() => {
                let next = state.vcompareCurrentFrameIdx + 1;
                if (next >= state.vcompareFramesData.length) next = 0;
                renderVCompareFrame(next);
            }, 120);
        }
    });

    // ==========================================================================
    // Difference Heatmap Pixel Inspector (Live RGB Sampler & Delta Comparison)
    // ==========================================================================
    const vcompareDiffImg = document.getElementById('vcompare-diff-img');
    const vcompareOrigImg = document.getElementById('vcompare-orig-img');
    const vcompareStegoImg = document.getElementById('vcompare-stego-img');

    const vcompareOffCanvasOri = document.createElement('canvas');
    const vcompareOffCtxOri = vcompareOffCanvasOri.getContext('2d', { willReadFrequently: true });
    const vcompareOffCanvasStego = document.createElement('canvas');
    const vcompareOffCtxStego = vcompareOffCanvasStego.getContext('2d', { willReadFrequently: true });
    let vcompareOriImageData = null;
    let vcompareStegoImageData = null;

    const elVcompCoords = document.getElementById('vcompare-insp-coords');
    const elVcompOri = document.getElementById('vcompare-val-ori');
    const elVcompStego = document.getElementById('vcompare-val-stego');
    const elVcompDelta = document.getElementById('vcompare-val-delta');
    const elVcompSwatchOri = document.getElementById('vcompare-swatch-ori');
    const elVcompSwatchStego = document.getElementById('vcompare-swatch-stego');
    const elVcompStatus = document.getElementById('vcompare-insp-status');

    function syncVCompareImageData(f) {
        if (!f) return;
        vcompareOriImageData = null;
        vcompareStegoImageData = null;

        // Reset HUD elements
        if (elVcompCoords) elVcompCoords.textContent = '(X: --, Y: --)';
        if (elVcompOri) elVcompOri.textContent = 'RGB(--, --, --)';
        if (elVcompStego) elVcompStego.textContent = 'RGB(--, --, --)';
        if (elVcompSwatchOri) elVcompSwatchOri.style.background = '#000';
        if (elVcompSwatchStego) elVcompSwatchStego.style.background = '#000';
        if (elVcompDelta) elVcompDelta.innerHTML = '<span style="color: var(--text-dim);">ΔR: 0</span> | <span style="color: var(--text-dim);">ΔG: 0</span> | <span style="color: var(--text-dim);">ΔB: 0</span>';
        if (elVcompStatus) {
            elVcompStatus.className = 'badge';
            elVcompStatus.style.background = 'rgba(148, 163, 184, 0.1)';
            elVcompStatus.style.color = 'var(--text-dim)';
            elVcompStatus.style.borderColor = 'transparent';
            elVcompStatus.textContent = f.hasWatermark ? '🔒 Watermarked (Hover to Inspect RGB)' : '⚪ Clean Frame';
        }

        if (f.origFrameBase64) {
            const imgO = new Image();
            imgO.crossOrigin = 'anonymous';
            imgO.onload = () => {
                if (imgO.naturalWidth > 0 && imgO.naturalHeight > 0) {
                    vcompareOffCanvasOri.width = imgO.naturalWidth;
                    vcompareOffCanvasOri.height = imgO.naturalHeight;
                    vcompareOffCtxOri.drawImage(imgO, 0, 0);
                    try {
                        vcompareOriImageData = vcompareOffCtxOri.getImageData(0, 0, imgO.naturalWidth, imgO.naturalHeight);
                    } catch (e) {
                        console.warn('Canvas read error on orig frame', e);
                    }
                }
            };
            imgO.src = f.origFrameBase64;
        }

        if (f.stegoFrameBase64) {
            const imgS = new Image();
            imgS.crossOrigin = 'anonymous';
            imgS.onload = () => {
                if (imgS.naturalWidth > 0 && imgS.naturalHeight > 0) {
                    vcompareOffCanvasStego.width = imgS.naturalWidth;
                    vcompareOffCanvasStego.height = imgS.naturalHeight;
                    vcompareOffCtxStego.drawImage(imgS, 0, 0);
                    try {
                        vcompareStegoImageData = vcompareOffCtxStego.getImageData(0, 0, imgS.naturalWidth, imgS.naturalHeight);
                    } catch (e) {
                        console.warn('Canvas read error on stego frame', e);
                    }
                }
            };
            imgS.src = f.stegoFrameBase64;
        }
    }

    function handleVComparePixelInspect(e, targetImg) {
        if (!targetImg || !vcompareOriImageData) return;
        const rect = targetImg.getBoundingClientRect();
        if (rect.width <= 0 || rect.height <= 0) return;

        const imgW = targetImg.naturalWidth || vcompareOriImageData.width;
        const imgH = targetImg.naturalHeight || vcompareOriImageData.height;
        if (imgW <= 0 || imgH <= 0) return;

        // Account for CSS object-fit: contain letterboxing
        const imgRatio = imgW / imgH;
        const elemRatio = rect.width / rect.height;
        let actualW = rect.width;
        let actualH = rect.height;
        let offsetX = 0;
        let offsetY = 0;

        if (elemRatio > imgRatio) {
            actualH = rect.height;
            actualW = rect.height * imgRatio;
            offsetX = (rect.width - actualW) / 2;
        } else {
            actualW = rect.width;
            actualH = rect.width / imgRatio;
            offsetY = (rect.height - actualH) / 2;
        }

        const relX = e.clientX - rect.left - offsetX;
        const relY = e.clientY - rect.top - offsetY;

        if (relX < 0 || relX >= actualW || relY < 0 || relY >= actualH) {
            return;
        }

        const x = Math.min(imgW - 1, Math.max(0, Math.floor((relX / actualW) * imgW)));
        const y = Math.min(imgH - 1, Math.max(0, Math.floor((relY / actualH) * imgH)));

        // Map coordinate to ImageData buffer
        const bufW = vcompareOriImageData.width;
        const bufH = vcompareOriImageData.height;
        const sampleX = Math.min(bufW - 1, Math.max(0, Math.floor((x / imgW) * bufW)));
        const sampleY = Math.min(bufH - 1, Math.max(0, Math.floor((y / imgH) * bufH)));
        const idx = (sampleY * bufW + sampleX) * 4;

        const rOri = vcompareOriImageData.data[idx];
        const gOri = vcompareOriImageData.data[idx + 1];
        const bOri = vcompareOriImageData.data[idx + 2];

        let rStego = rOri;
        let gStego = gOri;
        let bStego = bOri;

        if (vcompareStegoImageData && vcompareStegoImageData.data) {
            const sBufW = vcompareStegoImageData.width;
            const sBufH = vcompareStegoImageData.height;
            const sX = Math.min(sBufW - 1, Math.max(0, Math.floor((x / imgW) * sBufW)));
            const sY = Math.min(sBufH - 1, Math.max(0, Math.floor((y / imgH) * sBufH)));
            const sIdx = (sY * sBufW + sX) * 4;
            rStego = vcompareStegoImageData.data[sIdx];
            gStego = vcompareStegoImageData.data[sIdx + 1];
            bStego = vcompareStegoImageData.data[sIdx + 2];
        }

        const dR = rStego - rOri;
        const dG = gStego - gOri;
        const dB = bStego - bOri;
        const hasMod = (dR !== 0 || dG !== 0 || dB !== 0);

        if (elVcompCoords) elVcompCoords.textContent = `(X: ${x}, Y: ${y})`;
        if (elVcompOri) elVcompOri.textContent = `RGB(${rOri}, ${gOri}, ${bOri})`;
        if (elVcompStego) elVcompStego.textContent = `RGB(${rStego}, ${gStego}, ${bStego})`;
        if (elVcompSwatchOri) elVcompSwatchOri.style.background = `rgb(${rOri}, ${gOri}, ${bOri})`;
        if (elVcompSwatchStego) elVcompSwatchStego.style.background = `rgb(${rStego}, ${gStego}, ${bStego})`;

        if (elVcompDelta) {
            const signR = dR > 0 ? `+${dR}` : `${dR}`;
            const signG = dG > 0 ? `+${dG}` : `${dG}`;
            const signB = dB > 0 ? `+${dB}` : `${dB}`;
            elVcompDelta.innerHTML = `<span style="color: ${dR !== 0 ? '#ef4444' : 'var(--text-dim)'}; font-weight: ${dR !== 0 ? '700' : '400'}">🔴 ΔR: ${signR}</span> | <span style="color: ${dG !== 0 ? '#10b981' : 'var(--text-dim)'}; font-weight: ${dG !== 0 ? '700' : '400'}">🟢 ΔG: ${signG}</span> | <span style="color: ${dB !== 0 ? '#00ffe6' : 'var(--text-dim)'}; font-weight: ${dB !== 0 ? '700' : '400'}">🔵 ΔB: ${signB}</span>`;
        }

        if (elVcompStatus) {
            if (hasMod) {
                let mods = [];
                if (dR !== 0) mods.push(`ΔR:${dR > 0 ? '+' : ''}${dR}`);
                if (dG !== 0) mods.push(`ΔG:${dG > 0 ? '+' : ''}${dG}`);
                if (dB !== 0) mods.push(`ΔB:${dB > 0 ? '+' : ''}${dB}`);
                elVcompStatus.className = 'badge badge-accent';
                elVcompStatus.style.background = 'rgba(16, 185, 129, 0.2)';
                elVcompStatus.style.color = '#10b981';
                elVcompStatus.style.borderColor = 'rgba(16, 185, 129, 0.4)';
                elVcompStatus.innerHTML = `⚡ Modified [${mods.join(', ')}]`;
            } else {
                elVcompStatus.className = 'badge';
                elVcompStatus.style.background = 'rgba(148, 163, 184, 0.1)';
                elVcompStatus.style.color = 'var(--text-dim)';
                elVcompStatus.style.borderColor = 'transparent';
                elVcompStatus.innerHTML = `⚪ Untouched`;
            }
        }
    }

    vcompareDiffImg?.addEventListener('mousemove', (e) => handleVComparePixelInspect(e, vcompareDiffImg));
    vcompareOrigImg?.addEventListener('mousemove', (e) => handleVComparePixelInspect(e, vcompareOrigImg));
    vcompareStegoImg?.addEventListener('mousemove', (e) => handleVComparePixelInspect(e, vcompareStegoImg));

    function escapeHtml(str) {
        if (!str) return '';
        return str.replace(/[&<>'"]/g, tag => ({
            '&': '&amp;',
            '<': '&lt;',
            '>': '&gt;',
            "'": '&#39;',
            '"': '&quot;'
        }[tag] || tag));
    }

    function showToast(message, type = 'info') {
        const toast = document.getElementById('toast');
        if (!toast) return;
        toast.textContent = message;
        toast.className = `toast show toast-${type}`;
        setTimeout(() => {
            toast.className = 'toast';
        }, 4000);
    }

    // ==========================================================================
    // 🧪 TAB 5: Custom LSB & Carrier Comparison Lab
    // ==========================================================================
    function initCustomLsbLab() {
        const clsbDropzone = document.getElementById('clsb-dropzone');
        const clsbFileInput = document.getElementById('clsb-file-input');
        const clsbDropzoneContent = document.getElementById('clsb-dropzone-content');
        const clsbImgPreviewBox = document.getElementById('clsb-img-preview-box');
        const clsbImgThumb = document.getElementById('clsb-img-thumb');
        const clsbImgDimensions = document.getElementById('clsb-img-dimensions');
        const clsbImageBadge = document.getElementById('clsb-image-badge');

        const btnClsbSampleCarrier = document.getElementById('btn-clsb-sample-carrier');
        const btnClsbReset = document.getElementById('btn-clsb-reset');

        const presetButtons = document.querySelectorAll('.clsb-preset-btn');
        const masterCheckboxes = {
            R: document.getElementById('clsb-master-r'),
            G: document.getElementById('clsb-master-g'),
            B: document.getElementById('clsb-master-b')
        };
        const bitCheckboxes = document.querySelectorAll('.clsb-bit-chk');

        // Matrix Impact Bar Elements
        const clsbHvsBadge = document.getElementById('clsb-hvs-badge');
        const clsbMaxShift = document.getElementById('clsb-max-shift');
        const clsbActiveChannels = document.getElementById('clsb-active-channels');
        const clsbEstPsnr = document.getElementById('clsb-est-psnr');

        const clsbBppBadge = document.getElementById('clsb-bpp-badge');
        const clsbTotalCapBadge = document.getElementById('clsb-total-cap-badge');
        const clsbUsageText = document.getElementById('clsb-usage-text');
        const clsbUsageBar = document.getElementById('clsb-usage-bar');

        const clsbSecretInput = document.getElementById('clsb-secret-input');
        const clsbPasswordInput = document.getElementById('clsb-password-input');

        const btnClsbEmbed = document.getElementById('btn-clsb-embed');
        const btnClsbExtract = document.getElementById('btn-clsb-extract');

        const clsbAnalysisStatus = document.getElementById('clsb-analysis-status');
        const clsbMetricPsnr = document.getElementById('clsb-metric-psnr');
        const clsbPsnrBadge = document.getElementById('clsb-psnr-badge');
        const clsbMetricMse = document.getElementById('clsb-metric-mse');
        const clsbMetricModified = document.getElementById('clsb-metric-modified');
        const clsbMetricModpct = document.getElementById('clsb-metric-modpct');
        const clsbMetricPayload = document.getElementById('clsb-metric-payload');
        const clsbMetricUsage = document.getElementById('clsb-metric-usage');

        // ROI Selection Elements
        const clsbRoiRadios = document.querySelectorAll('input[name="clsb-roi-mode"]');
        const clsbRoiStatusBadge = document.getElementById('clsb-roi-status-badge');
        const clsbManualRoiControls = document.getElementById('clsb-manual-roi-controls');
        const clsbAiRoiControls = document.getElementById('clsb-ai-roi-controls');
        const clsbRoiX = document.getElementById('clsb-roi-x');
        const clsbRoiY = document.getElementById('clsb-roi-y');
        const clsbRoiW = document.getElementById('clsb-roi-w');
        const clsbRoiH = document.getElementById('clsb-roi-h');
        const btnClsbRoiCenter = document.getElementById('btn-clsb-roi-center');
        const btnClsbRoiHalf = document.getElementById('btn-clsb-roi-half');
        const btnClsbRoiBottom = document.getElementById('btn-clsb-roi-bottom');
        const btnClsbRoiFull = document.getElementById('btn-clsb-roi-full');

        // Secret Logo Attachment Elements
        const clsbLogoFileInput = document.getElementById('clsb-logo-file-input');
        const btnClsbSelectLogo = document.getElementById('btn-clsb-select-logo');
        const btnClsbClearLogo = document.getElementById('btn-clsb-clear-logo');
        const clsbLogoStatus = document.getElementById('clsb-logo-status');
        const clsbLogoPreviewBox = document.getElementById('clsb-logo-preview-box');
        const clsbLogoThumb = document.getElementById('clsb-logo-thumb');
        const clsbLogoName = document.getElementById('clsb-logo-name');
        const clsbLogoSize = document.getElementById('clsb-logo-size');

        // Mode Switcher Toolbar
        const btnModeSide = document.getElementById('btn-clsb-mode-side');
        const btnModeDiff = document.getElementById('btn-clsb-mode-diff');
        const btnModeSim = document.getElementById('btn-clsb-mode-sim');
        const btnClsbDownload = document.getElementById('btn-clsb-download');
        const btnClsbDownloadCarrier = document.getElementById('btn-clsb-download-carrier');
        const btnClsbSendComparator = document.getElementById('btn-clsb-send-comparator');

        // View Containers
        const viewportCard = document.querySelector('.clsb-comparison-viewport-card');
        const clsbPreviewPlaceholder = document.getElementById('clsb-preview-placeholder');
        const clsbViewSide = document.getElementById('clsb-view-side');
        const clsbViewDiff = document.getElementById('clsb-view-diff');
        const clsbViewSim = document.getElementById('clsb-view-sim');

        // Side by side elements
        const clsbRoiCanvas = document.getElementById('clsb-roi-canvas');
        const clsbRoiCanvasPh = document.getElementById('clsb-roi-canvas-ph');
        const clsbRoiHintText = document.getElementById('clsb-roi-hint-text');
        const clsbRoiTargetBadge = document.getElementById('clsb-roi-target-badge');
        const btnClsbRunAi = document.getElementById('btn-clsb-run-ai');
        const clsbAiStatusText = document.getElementById('clsb-ai-status-text');

        const clsbStegoTitle = document.getElementById('clsb-stego-title');
        const clsbSideImgStego = document.getElementById('clsb-side-img-stego');
        const clsbSideStegoPh = document.getElementById('clsb-side-stego-ph');
        const clsbSideBppBadge = document.getElementById('clsb-side-bpp-badge');
        const clsbStegoSubtext = document.getElementById('clsb-stego-subtext');

        // Diff Heatmap
        const clsbPreviewDiff = document.getElementById('clsb-preview-diff');
        const clsbSimDiffCanvas = document.getElementById('clsb-sim-diff-canvas');
        const clsbDiffPlaceholder = document.getElementById('clsb-diff-placeholder');
        const clsbDiffStatusLabel = document.getElementById('clsb-diff-status-label');
        const clsbDiffSourceBadge = document.getElementById('clsb-diff-source-badge');

        // Simulation Canvas
        const clsbSimCanvas = document.getElementById('clsb-sim-canvas');

        // RGB Inspector HUD Elements
        const clsbInspCoords = document.getElementById('clsb-insp-coords');
        const clsbInspStatusBadge = document.getElementById('clsb-insp-status-badge');
        const clsbValOri = document.getElementById('clsb-val-ori');
        const clsbSwatchOri = document.getElementById('clsb-swatch-ori');
        const clsbValStego = document.getElementById('clsb-val-stego');
        const clsbSwatchStego = document.getElementById('clsb-swatch-stego');
        const clsbValDelta = document.getElementById('clsb-val-delta');

        // Extracted Result Elements
        const clsbExtractResultBox = document.getElementById('clsb-extract-result-box');
        const clsbExtractBadge = document.getElementById('clsb-extract-badge');
        const clsbExtractedText = document.getElementById('clsb-extracted-text');
        const btnClsbCopyExtracted = document.getElementById('btn-clsb-copy-extracted');
        const clsbExtractedLogoContainer = document.getElementById('clsb-extracted-logo-container');
        const clsbExtractedLogoImg = document.getElementById('clsb-extracted-logo-img');
        const btnClsbDownloadExtractedLogo = document.getElementById('btn-clsb-download-extracted-logo');

        // Image Intelligence Elements
        const clsbIntelCard = document.getElementById('clsb-intel-card');
        const clsbIntelSourceBadge = document.getElementById('clsb-intel-source-badge');
        const btnClsbIntelTheme = document.getElementById('btn-clsb-intel-theme');
        const btnClsbCopyIntel = document.getElementById('btn-clsb-copy-intel');
        const clsbIntelRes = document.getElementById('clsb-intel-res');
        const clsbIntelSize = document.getElementById('clsb-intel-size');
        const clsbIntelFormat = document.getElementById('clsb-intel-format');
        const clsbModR = document.getElementById('clsb-mod-r');
        const clsbModG = document.getElementById('clsb-mod-g');
        const clsbModB = document.getElementById('clsb-mod-b');
        const clsbModL = document.getElementById('clsb-mod-l');
        const clsbIntelChartWrap = document.getElementById('clsb-intel-chart-wrap');
        const clsbIntelCanvas = document.getElementById('clsb-intel-canvas');
        const clsbIntelHoverBadge = document.getElementById('clsb-intel-hover-badge');
        const clsbIntelNearBlack = document.getElementById('clsb-intel-near-black');
        const clsbIntelNearWhite = document.getElementById('clsb-intel-near-white');
        const clsbIntelRange = document.getElementById('clsb-intel-range');
        const clsbIntelChBtns = document.querySelectorAll('#clsb-intel-ch-group [data-ch]');

        let chartTheme = (document.documentElement.getAttribute('data-theme') === 'light') ? 'light' : 'dark';
        let activeHistChannel = 'all'; // 'all', 'r', 'g', 'b', 'l'
        let lastIntelStats = null;

        // Internal State
        let clsbCarrierFile = null;
        let clsbCarrierDataUrl = null;
        let clsbCarrierImage = null; // { width, height }
        let clsbStegoDataUrl = null;
        let clsbDiffDataUrl = null;
        let clsbStegoFile = null;
        let clsbCurrentMode = 'side'; // 'side', 'diff', 'sim'
        let clsbRoiMode = 'full'; // 'full', 'manual', 'ai'
        let clsbLogoFile = null;
        let clsbExtractedLogoBase64 = null;

        // Interactive Canvas ROI State
        let isDrawingClsbRoi = false;
        let clsbDragStart = { x: 0, y: 0 };
        let clsbAiOverlayImage = null;

        // Offscreen canvases for fast pixel inspection
        const offCanvasOri = document.createElement('canvas');
        const offCtxOri = offCanvasOri.getContext('2d');
        const offCanvasStego = document.createElement('canvas');
        const offCtxStego = offCanvasStego.getContext('2d');
        let oriImageData = null;
        let stegoImageData = null;
        let simImageData = null;

        function getClsbRoiParams() {
            const rx = parseInt(clsbRoiX?.value || '0', 10) || 0;
            const ry = parseInt(clsbRoiY?.value || '0', 10) || 0;
            const rw = parseInt(clsbRoiW?.value || '0', 10) || 0;
            const rh = parseInt(clsbRoiH?.value || '0', 10) || 0;
            return { mode: clsbRoiMode, x: rx, y: ry, w: rw, h: rh };
        }

        // Redraw ROI Canvas with original image + optional AI contour overlay + optional manual bounding box
        function redrawClsbRoiCanvas() {
            if (!oriImageData || !clsbRoiCanvas) return;
            const ctx = clsbRoiCanvas.getContext('2d');
            ctx.clearRect(0, 0, clsbRoiCanvas.width, clsbRoiCanvas.height);
            ctx.putImageData(oriImageData, 0, 0);

            // Draw AI contour overlay if in AI mode and overlay is available
            if (clsbRoiMode === 'ai' && clsbAiOverlayImage) {
                ctx.drawImage(clsbAiOverlayImage, 0, 0);
            }

            // Draw manual bounding box if in manual mode
            if (clsbRoiMode === 'manual') {
                const roi = getClsbRoiParams();
                if (roi.w > 0 && roi.h > 0) {
                    ctx.save();
                    ctx.strokeStyle = '#00ffe6';
                    ctx.lineWidth = Math.max(2, Math.round(clsbRoiCanvas.width / 300));
                    ctx.strokeRect(roi.x, roi.y, roi.w, roi.h);

                    ctx.fillStyle = 'rgba(0, 255, 230, 0.22)';
                    ctx.fillRect(roi.x, roi.y, roi.w, roi.h);

                    // Corner handles & text badge
                    ctx.fillStyle = '#00ffe6';
                    const fontSize = Math.max(12, Math.round(clsbRoiCanvas.width / 40));
                    ctx.font = `bold ${fontSize}px sans-serif`;
                    ctx.fillText(`ROI Box: ${roi.w}×${roi.h}px`, roi.x + 6, Math.max(fontSize + 4, roi.y - 6));
                    ctx.restore();
                }
            }
        }

        // Canvas interactive mouse dragging to draw manual ROI box
        clsbRoiCanvas?.addEventListener('mousedown', (e) => {
            if (clsbRoiMode !== 'manual' || !clsbCarrierImage) return;
            const rect = clsbRoiCanvas.getBoundingClientRect();
            const scaleX = clsbRoiCanvas.width / rect.width;
            const scaleY = clsbRoiCanvas.height / rect.height;

            isDrawingClsbRoi = true;
            clsbDragStart = {
                x: Math.round((e.clientX - rect.left) * scaleX),
                y: Math.round((e.clientY - rect.top) * scaleY)
            };
        });

        clsbRoiCanvas?.addEventListener('mousemove', (e) => {
            if (!isDrawingClsbRoi || !clsbCarrierImage) return;
            const rect = clsbRoiCanvas.getBoundingClientRect();
            const scaleX = clsbRoiCanvas.width / rect.width;
            const scaleY = clsbRoiCanvas.height / rect.height;

            const curX = Math.round((e.clientX - rect.left) * scaleX);
            const curY = Math.round((e.clientY - rect.top) * scaleY);

            const x = Math.max(0, Math.min(clsbDragStart.x, curX));
            const y = Math.max(0, Math.min(clsbDragStart.y, curY));
            const w = Math.min(clsbCarrierImage.width - x, Math.abs(curX - clsbDragStart.x));
            const h = Math.min(clsbCarrierImage.height - y, Math.abs(curY - clsbDragStart.y));

            if (clsbRoiX) clsbRoiX.value = x;
            if (clsbRoiY) clsbRoiY.value = y;
            if (clsbRoiW) clsbRoiW.value = Math.max(1, w);
            if (clsbRoiH) clsbRoiH.value = Math.max(1, h);

            redrawClsbRoiCanvas();
            updateCapacityBudget();
        });

        window.addEventListener('mouseup', () => {
            if (isDrawingClsbRoi) {
                isDrawingClsbRoi = false;
                const rw = parseInt(clsbRoiW?.value || '0', 10);
                const rh = parseInt(clsbRoiH?.value || '0', 10);
                // Tap safety: if click was a microscopic single tap (<= 10px), center a clean 200x200 box
                if ((rw <= 10 || rh <= 10) && clsbCarrierImage) {
                    const boxSize = Math.min(200, Math.min(clsbCarrierImage.width, clsbCarrierImage.height));
                    const tapX = clsbDragStart.x;
                    const tapY = clsbDragStart.y;
                    const newX = Math.max(0, Math.min(clsbCarrierImage.width - boxSize, tapX - Math.floor(boxSize / 2)));
                    const newY = Math.max(0, Math.min(clsbCarrierImage.height - boxSize, tapY - Math.floor(boxSize / 2)));
                    if (clsbRoiX) clsbRoiX.value = newX;
                    if (clsbRoiY) clsbRoiY.value = newY;
                    if (clsbRoiW) clsbRoiW.value = boxSize;
                    if (clsbRoiH) clsbRoiH.value = boxSize;
                    redrawClsbRoiCanvas();
                }
                updateCapacityBudget();
            }
        });

        // Touchscreen support for smartphones and tablets
        clsbRoiCanvas?.addEventListener('touchstart', (e) => {
            if (clsbRoiMode !== 'manual' || !clsbCarrierImage || !e.touches || !e.touches[0]) return;
            e.preventDefault();
            const touch = e.touches[0];
            const rect = clsbRoiCanvas.getBoundingClientRect();
            const scaleX = clsbRoiCanvas.width / rect.width;
            const scaleY = clsbRoiCanvas.height / rect.height;

            isDrawingClsbRoi = true;
            clsbDragStart = {
                x: Math.round((touch.clientX - rect.left) * scaleX),
                y: Math.round((touch.clientY - rect.top) * scaleY)
            };
        }, { passive: false });

        clsbRoiCanvas?.addEventListener('touchmove', (e) => {
            if (!isDrawingClsbRoi || !clsbCarrierImage || !e.touches || !e.touches[0]) return;
            e.preventDefault();
            const touch = e.touches[0];
            const rect = clsbRoiCanvas.getBoundingClientRect();
            const scaleX = clsbRoiCanvas.width / rect.width;
            const scaleY = clsbRoiCanvas.height / rect.height;

            const curX = Math.round((touch.clientX - rect.left) * scaleX);
            const curY = Math.round((touch.clientY - rect.top) * scaleY);

            const x = Math.max(0, Math.min(clsbDragStart.x, curX));
            const y = Math.max(0, Math.min(clsbDragStart.y, curY));
            const w = Math.min(clsbCarrierImage.width - x, Math.abs(curX - clsbDragStart.x));
            const h = Math.min(clsbCarrierImage.height - y, Math.abs(curY - clsbDragStart.y));

            if (clsbRoiX) clsbRoiX.value = x;
            if (clsbRoiY) clsbRoiY.value = y;
            if (clsbRoiW) clsbRoiW.value = Math.max(1, w);
            if (clsbRoiH) clsbRoiH.value = Math.max(1, h);

            redrawClsbRoiCanvas();
            updateCapacityBudget();
        }, { passive: false });

        window.addEventListener('touchend', () => {
            if (isDrawingClsbRoi) {
                isDrawingClsbRoi = false;
                const rw = parseInt(clsbRoiW?.value || '0', 10);
                const rh = parseInt(clsbRoiH?.value || '0', 10);
                // Tap safety: if touch was a quick tap (<= 10px), center a clean 200x200 box around tap point
                if ((rw <= 10 || rh <= 10) && clsbCarrierImage) {
                    const boxSize = Math.min(200, Math.min(clsbCarrierImage.width, clsbCarrierImage.height));
                    const tapX = clsbDragStart.x;
                    const tapY = clsbDragStart.y;
                    const newX = Math.max(0, Math.min(clsbCarrierImage.width - boxSize, tapX - Math.floor(boxSize / 2)));
                    const newY = Math.max(0, Math.min(clsbCarrierImage.height - boxSize, tapY - Math.floor(boxSize / 2)));
                    if (clsbRoiX) clsbRoiX.value = newX;
                    if (clsbRoiY) clsbRoiY.value = newY;
                    if (clsbRoiW) clsbRoiW.value = boxSize;
                    if (clsbRoiH) clsbRoiH.value = boxSize;
                    redrawClsbRoiCanvas();
                }
                updateCapacityBudget();
            }
        });

        // Run AI Detection Function
        async function runClsbAiDetection() {
            if (!clsbCarrierFile) {
                showToast('Please upload or generate a carrier image first.', 'warning');
                return;
            }

            if (btnClsbRunAi) btnClsbRunAi.disabled = true;
            if (clsbAiStatusText) {
                clsbAiStatusText.textContent = '⏳ YOLOv8 Analyzing...';
                clsbAiStatusText.className = 'badge badge-warning';
            }

            try {
                const formData = new FormData();
                formData.append('file', clsbCarrierFile);

                const res = await fetch('/api/stego/detect-roi', {
                    method: 'POST',
                    body: formData
                });

                const data = await res.json();
                if (data.success) {
                    const overlay = new Image();
                    overlay.onload = () => {
                        clsbAiOverlayImage = overlay;
                        redrawClsbRoiCanvas();
                        if (clsbAiStatusText) {
                            clsbAiStatusText.textContent = `✓ Human Silhouette (${data.roiCoveragePercent}%)`;
                            clsbAiStatusText.className = 'badge badge-success';
                        }
                        if (clsbRoiStatusBadge) {
                            clsbRoiStatusBadge.textContent = `🤖 AI Silhouette (${data.roiCoveragePercent}%)`;
                        }
                        if (clsbRoiTargetBadge) {
                            clsbRoiTargetBadge.textContent = `AI Silhouette (${data.roiCoveragePercent}%)`;
                        }
                        showToast(`🤖 YOLOv8 detected human silhouette! (${data.roiCoveragePercent}% coverage)`, 'success');
                        updateCapacityBudget();
                    };
                    overlay.src = data.previewOverlayBase64;
                } else {
                    throw new Error(data.errorMessage || 'AI Detection failed');
                }
            } catch (err) {
                console.error('AI Detection Error:', err);
                if (clsbAiStatusText) {
                    clsbAiStatusText.textContent = 'AI Detection Error';
                    clsbAiStatusText.className = 'badge badge-danger';
                }
                showToast('AI Detection failed: ' + err.message, 'error');
            } finally {
                if (btnClsbRunAi) btnClsbRunAi.disabled = false;
            }
        }

        btnClsbRunAi?.addEventListener('click', runClsbAiDetection);

        // ROI Radio Listeners
        clsbRoiRadios.forEach(radio => {
            radio.addEventListener('change', () => {
                clsbRoiMode = radio.value;
                if (clsbManualRoiControls) clsbManualRoiControls.style.display = (clsbRoiMode === 'manual') ? 'block' : 'none';
                if (clsbAiRoiControls) clsbAiRoiControls.style.display = (clsbRoiMode === 'ai') ? 'block' : 'none';

                if (clsbRoiHintText) {
                    if (clsbRoiMode === 'manual') {
                        clsbRoiHintText.textContent = '💡 直接在上方图像按住鼠标拖拽，即可直观画出选区框';
                        clsbRoiHintText.style.display = 'block';
                    } else if (clsbRoiMode === 'ai') {
                        clsbRoiHintText.textContent = '🤖 YOLOv8 人体轮廓已高亮显示于上方画布中';
                        clsbRoiHintText.style.display = 'block';
                    } else {
                        clsbRoiHintText.textContent = '🌐 全图载体嵌入 (100% 画面覆盖)';
                        clsbRoiHintText.style.display = 'block';
                    }
                }

                if (clsbRoiStatusBadge) {
                    if (clsbRoiMode === 'full') clsbRoiStatusBadge.textContent = 'Full Carrier (100%)';
                    else if (clsbRoiMode === 'manual') clsbRoiStatusBadge.textContent = 'Manual Bounding Box';
                    else if (clsbRoiMode === 'ai') clsbRoiStatusBadge.textContent = 'AI Human Silhouette';
                }
                if (clsbRoiTargetBadge) {
                    if (clsbRoiMode === 'full') clsbRoiTargetBadge.textContent = 'Full (100%)';
                    else if (clsbRoiMode === 'manual') clsbRoiTargetBadge.textContent = 'Manual Box';
                    else if (clsbRoiMode === 'ai') clsbRoiTargetBadge.textContent = 'AI Silhouette';
                }

                if (clsbRoiMode === 'ai') {
                    if (clsbCarrierFile && !clsbAiOverlayImage) {
                        runClsbAiDetection();
                    } else {
                        redrawClsbRoiCanvas();
                    }
                } else {
                    redrawClsbRoiCanvas();
                }

                updateCapacityBudget();
            });
        });

        [clsbRoiX, clsbRoiY, clsbRoiW, clsbRoiH].forEach(inp => {
            inp?.addEventListener('input', () => {
                redrawClsbRoiCanvas();
                updateCapacityBudget();
            });
        });

        btnClsbRoiCenter?.addEventListener('click', () => {
            if (clsbCarrierImage) {
                const w = clsbCarrierImage.width;
                const h = clsbCarrierImage.height;
                if (clsbRoiX) clsbRoiX.value = Math.floor(w / 4);
                if (clsbRoiY) clsbRoiY.value = Math.floor(h / 4);
                if (clsbRoiW) clsbRoiW.value = Math.floor(w / 2);
                if (clsbRoiH) clsbRoiH.value = Math.floor(h / 2);
                redrawClsbRoiCanvas();
                updateCapacityBudget();
            }
        });

        btnClsbRoiHalf?.addEventListener('click', () => {
            if (clsbCarrierImage) {
                const w = clsbCarrierImage.width;
                const h = clsbCarrierImage.height;
                if (clsbRoiX) clsbRoiX.value = 0;
                if (clsbRoiY) clsbRoiY.value = 0;
                if (clsbRoiW) clsbRoiW.value = w;
                if (clsbRoiH) clsbRoiH.value = Math.floor(h / 2);
                redrawClsbRoiCanvas();
                updateCapacityBudget();
            }
        });

        btnClsbRoiBottom?.addEventListener('click', () => {
            if (clsbCarrierImage) {
                const w = clsbCarrierImage.width;
                const h = clsbCarrierImage.height;
                if (clsbRoiX) clsbRoiX.value = 0;
                if (clsbRoiY) clsbRoiY.value = Math.floor(h / 2);
                if (clsbRoiW) clsbRoiW.value = w;
                if (clsbRoiH) clsbRoiH.value = Math.ceil(h / 2);
                redrawClsbRoiCanvas();
                updateCapacityBudget();
            }
        });

        btnClsbRoiFull?.addEventListener('click', () => {
            if (clsbCarrierImage) {
                const w = clsbCarrierImage.width;
                const h = clsbCarrierImage.height;
                if (clsbRoiX) clsbRoiX.value = 0;
                if (clsbRoiY) clsbRoiY.value = 0;
                if (clsbRoiW) clsbRoiW.value = w;
                if (clsbRoiH) clsbRoiH.value = h;
                redrawClsbRoiCanvas();
                updateCapacityBudget();
            }
        });

        // Secret Logo Attachment Listeners
        btnClsbSelectLogo?.addEventListener('click', () => clsbLogoFileInput?.click());

        clsbLogoFileInput?.addEventListener('change', () => {
            if (clsbLogoFileInput.files && clsbLogoFileInput.files[0]) {
                const f = clsbLogoFileInput.files[0];
                clsbLogoFile = f;
                if (clsbLogoStatus) clsbLogoStatus.textContent = 'Attached';
                if (clsbLogoName) clsbLogoName.textContent = f.name;
                if (clsbLogoSize) clsbLogoSize.textContent = formatBytes(f.size);
                if (btnClsbClearLogo) btnClsbClearLogo.style.display = 'inline-flex';

                const r = new FileReader();
                r.onload = (e) => {
                    if (clsbLogoThumb) clsbLogoThumb.src = e.target.result;
                    if (clsbLogoPreviewBox) clsbLogoPreviewBox.style.display = 'flex';
                };
                r.readAsDataURL(f);
                updateCapacityBudget();
                showToast(`🖼️ Secret logo selected: ${f.name} (${formatBytes(f.size)})`, 'info');
            }
        });

        btnClsbClearLogo?.addEventListener('click', () => {
            clsbLogoFile = null;
            if (clsbLogoFileInput) clsbLogoFileInput.value = '';
            if (clsbLogoStatus) clsbLogoStatus.textContent = 'No logo attached';
            if (clsbLogoPreviewBox) clsbLogoPreviewBox.style.display = 'none';
            if (btnClsbClearLogo) btnClsbClearLogo.style.display = 'none';
            updateCapacityBudget();
            showToast('Secret logo removed.', 'info');
        });

        btnClsbDownloadExtractedLogo?.addEventListener('click', () => {
            if (clsbExtractedLogoBase64) {
                triggerDownload(clsbExtractedLogoBase64, 'extracted_secret_logo.png');
            }
        });

        // Presets Definition
        const presets = {
            stealth: {
                R: [],
                G: [],
                B: [0]
            },
            balanced: {
                R: [0],
                G: [0],
                B: [0, 1]
            },
            high: {
                R: [0, 1, 2],
                G: [0, 1, 2],
                B: [0, 1, 2]
            },
            red: {
                R: [0, 1],
                G: [],
                B: []
            },
            green: {
                R: [],
                G: [0, 1],
                B: []
            },
            blue: {
                R: [],
                G: [],
                B: [0, 1, 2]
            }
        };

        function getClsbConfig() {
            const bitsR = [];
            const bitsG = [];
            const bitsB = [];

            for (let b = 0; b <= 3; b++) {
                if (document.getElementById(`clsb-r-${b}`)?.checked) bitsR.push(b);
                if (document.getElementById(`clsb-g-${b}`)?.checked) bitsG.push(b);
                if (document.getElementById(`clsb-b-${b}`)?.checked) bitsB.push(b);
            }

            return {
                EnableR: bitsR.length > 0,
                EnableG: bitsG.length > 0,
                EnableB: bitsB.length > 0,
                BitsR: bitsR,
                BitsG: bitsG,
                BitsB: bitsB
            };
        }

        function renderClsbDiffHeatmap() {
            if (!clsbCarrierFile || !oriImageData) {
                if (clsbPreviewDiff) clsbPreviewDiff.style.display = 'none';
                if (clsbSimDiffCanvas) clsbSimDiffCanvas.style.display = 'none';
                if (clsbDiffPlaceholder) clsbDiffPlaceholder.style.display = 'block';
                return;
            }

            if (clsbStegoDataUrl && clsbDiffDataUrl) {
                // Real stego difference heatmap
                if (clsbSimDiffCanvas) clsbSimDiffCanvas.style.display = 'none';
                if (clsbDiffPlaceholder) clsbDiffPlaceholder.style.display = 'none';
                if (clsbPreviewDiff) {
                    clsbPreviewDiff.src = clsbDiffDataUrl;
                    clsbPreviewDiff.style.display = 'block';
                }
                if (clsbDiffStatusLabel) clsbDiffStatusLabel.textContent = '35× 放大色彩通道改动热力图 (Real Stego Payload Delta)';
                if (clsbDiffSourceBadge) {
                    clsbDiffSourceBadge.textContent = 'Stego Embedded';
                    clsbDiffSourceBadge.className = 'badge badge-success';
                }
            } else {
                // Real-time matrix simulation heatmap
                if (clsbPreviewDiff) clsbPreviewDiff.style.display = 'none';
                if (clsbDiffPlaceholder) clsbDiffPlaceholder.style.display = 'none';
                if (clsbSimDiffCanvas) {
                    const w = oriImageData.width;
                    const h = oriImageData.height;
                    clsbSimDiffCanvas.width = w;
                    clsbSimDiffCanvas.height = h;
                    const ctx = clsbSimDiffCanvas.getContext('2d');
                    const diffImg = ctx.createImageData(w, h);
                    const srcOri = oriImageData.data;

                    if (!simImageData) {
                        renderMatrixLiveSimulation();
                    }
                    const srcSim = simImageData ? simImageData.data : srcOri;
                    const dst = diffImg.data;
                    const totalPx = w * h;

                    for (let i = 0; i < totalPx; i++) {
                        const idx = i * 4;
                        const dR = Math.abs(srcSim[idx] - srcOri[idx]);
                        const dG = Math.abs(srcSim[idx + 1] - srcOri[idx + 1]);
                        const dB = Math.abs(srcSim[idx + 2] - srcOri[idx + 2]);

                        dst[idx] = Math.min(255, dR * 35);
                        dst[idx + 1] = Math.min(255, dG * 35);
                        dst[idx + 2] = Math.min(255, dB * 35);
                        dst[idx + 3] = 255;
                    }
                    ctx.putImageData(diffImg, 0, 0);
                    clsbSimDiffCanvas.style.display = 'block';
                }
                if (clsbDiffStatusLabel) clsbDiffStatusLabel.textContent = '35× 放大色彩通道改动热力图 (Live Matrix Bit-Plane Simulation)';
                if (clsbDiffSourceBadge) {
                    clsbDiffSourceBadge.textContent = 'Live Matrix Simulation';
                    clsbDiffSourceBadge.className = 'badge badge-accent';
                }
            }
        }

        function switchViewMode(mode) {
            clsbCurrentMode = mode || 'side';
            [btnModeSide, btnModeDiff, btnModeSim].forEach(btn => btn?.classList.remove('active'));

            if (clsbViewSide) clsbViewSide.style.display = 'none';
            if (clsbViewDiff) clsbViewDiff.style.display = 'none';
            if (clsbViewSim) clsbViewSim.style.display = 'none';

            if (!clsbCarrierFile) {
                if (clsbPreviewPlaceholder) clsbPreviewPlaceholder.style.display = 'block';
                return;
            }

            if (clsbPreviewPlaceholder) clsbPreviewPlaceholder.style.display = 'none';

            if (clsbCurrentMode === 'side') {
                btnModeSide?.classList.add('active');
                if (clsbViewSide) clsbViewSide.style.display = 'grid';
                redrawClsbRoiCanvas();
            } else if (clsbCurrentMode === 'diff') {
                btnModeDiff?.classList.add('active');
                if (clsbViewDiff) clsbViewDiff.style.display = 'block';
                renderClsbDiffHeatmap();
            } else if (clsbCurrentMode === 'sim') {
                btnModeSim?.classList.add('active');
                if (clsbViewSim) clsbViewSim.style.display = 'block';
                renderMatrixLiveSimulation();
            }
        }

        btnModeSide?.addEventListener('click', () => switchViewMode('side'));
        btnModeDiff?.addEventListener('click', () => switchViewMode('diff'));
        btnModeSim?.addEventListener('click', () => switchViewMode('sim'));

        function updateMatrixDisplay() {
            const cfg = getClsbConfig();
            const chBits = {
                R: cfg.BitsR.length,
                G: cfg.BitsG.length,
                B: cfg.BitsB.length
            };
            const totalBits = chBits.R + chBits.G + chBits.B;

            ['R', 'G', 'B'].forEach(ch => {
                const count = chBits[ch];
                const depthEl = document.getElementById(`clsb-depth-${ch.toLowerCase()}`);
                if (depthEl) {
                    depthEl.textContent = `${count} bit${count === 1 ? '' : 's'}/px`;
                }
                const masterEl = masterCheckboxes[ch];
                if (masterEl) {
                    masterEl.checked = (count > 0);
                    masterEl.indeterminate = (count > 0 && count < 4);
                }
            });

            if (clsbBppBadge) {
                clsbBppBadge.textContent = `${totalBits} bpp`;
            }

            // Calculate Max Theoretical Color Shift per channel
            let shiftR = 0, shiftG = 0, shiftB = 0;
            cfg.BitsR.forEach(b => shiftR += (1 << b));
            cfg.BitsG.forEach(b => shiftG += (1 << b));
            cfg.BitsB.forEach(b => shiftB += (1 << b));
            const maxShift = Math.max(shiftR, shiftG, shiftB);

            if (clsbMaxShift) {
                clsbMaxShift.textContent = `±${maxShift} level${maxShift === 1 ? '' : 's'} (${(maxShift / 255 * 100).toFixed(2)}%)`;
            }

            if (clsbActiveChannels) {
                clsbActiveChannels.innerHTML = `🔴 R(${chBits.R}b/±${shiftR}) 🟢 G(${chBits.G}b/±${shiftG}) 🔵 B(${chBits.B}b/±${shiftB})`;
            }

            // Estimate PSNR and HVS rating based on max shift and total bits
            if (clsbEstPsnr && clsbHvsBadge) {
                if (totalBits === 0) {
                    clsbEstPsnr.textContent = '∞ dB (Pure Raw)';
                    clsbHvsBadge.textContent = 'No Bits Allocated';
                    clsbHvsBadge.className = 'badge';
                } else if (maxShift <= 1) {
                    clsbEstPsnr.textContent = '> 80 dB (Ultra-Stealth)';
                    clsbHvsBadge.textContent = '🛡️ 100% Imperceptible';
                    clsbHvsBadge.className = 'badge badge-success';
                } else if (maxShift <= 3) {
                    clsbEstPsnr.textContent = '~55 - 60 dB (Balanced)';
                    clsbHvsBadge.textContent = '⚖️ High Fidelity';
                    clsbHvsBadge.className = 'badge badge-accent';
                } else if (maxShift <= 7) {
                    clsbEstPsnr.textContent = '~42 - 48 dB (Capacity)';
                    clsbHvsBadge.textContent = '🔍 Faint Micro-Texture';
                    clsbHvsBadge.className = 'badge badge-warning';
                } else {
                    clsbEstPsnr.textContent = '~32 - 38 dB (Noisy)';
                    clsbHvsBadge.textContent = '⚠️ Visible Color Grain';
                    clsbHvsBadge.className = 'badge badge-danger';
                }
            }

            updateCapacityBudget(totalBits);

            // Trigger Live Matrix Simulation on Canvas immediately!
            renderMatrixLiveSimulation();
        }

        function renderMatrixLiveSimulation() {
            if (!oriImageData || !clsbSimCanvas) return;
            const w = oriImageData.width;
            const h = oriImageData.height;
            clsbSimCanvas.width = w;
            clsbSimCanvas.height = h;
            const ctx = clsbSimCanvas.getContext('2d');

            const simData = ctx.createImageData(w, h);
            const src = oriImageData.data;
            const dst = simData.data;

            const cfg = getClsbConfig();
            const bitsR = cfg.BitsR;
            const bitsG = cfg.BitsG;
            const bitsB = cfg.BitsB;

            // Fast pseudo-random simulation with deterministic LCG for flicker-free rendering
            let randSeed = 123456789;
            function nextRand() {
                randSeed = (randSeed * 1664525 + 1013904223) & 0xffffffff;
                return randSeed >>> 16;
            }

            const totalPx = w * h;
            for (let i = 0; i < totalPx; i++) {
                const idx = i * 4;
                let r = src[idx];
                let g = src[idx + 1];
                let b = src[idx + 2];
                dst[idx + 3] = src[idx + 3];

                const rnd = nextRand();

                // Apply simulated bit perturbations
                bitsR.forEach((bp, bi) => {
                    const mask = 1 << bp;
                    const bitVal = (rnd >> (bi % 16)) & 1;
                    r = (r & ~mask) | (bitVal << bp);
                });

                bitsG.forEach((bp, bi) => {
                    const mask = 1 << bp;
                    const bitVal = (rnd >> ((bi + 4) % 16)) & 1;
                    g = (g & ~mask) | (bitVal << bp);
                });

                bitsB.forEach((bp, bi) => {
                    const mask = 1 << bp;
                    const bitVal = (rnd >> ((bi + 8) % 16)) & 1;
                    b = (b & ~mask) | (bitVal << bp);
                });

                dst[idx] = r;
                dst[idx + 1] = g;
                dst[idx + 2] = b;
            }

            ctx.putImageData(simData, 0, 0);
            simImageData = simData;

            // If viewing diff mode and not embedded yet, refresh simulation diff heatmap
            if (clsbCurrentMode === 'diff' && !clsbStegoDataUrl) {
                renderClsbDiffHeatmap();
            }

            // Update Image Intelligence with live matrix simulation if not embedded yet
            if (!stegoImageData) {
                computeAndRenderImageIntelligence();
            }
        }

        // Attach Interactive Pixel-Level RGB Micro-Inspector
        function attachPixelInspector(container) {
            if (!container) return;
            container.addEventListener('mousemove', (e) => {
                if (!oriImageData) return;
                const rect = container.getBoundingClientRect();
                const scaleX = oriImageData.width / rect.width;
                const scaleY = oriImageData.height / rect.height;

                const clientX = e.clientX - rect.left;
                const clientY = e.clientY - rect.top;
                const x = Math.floor(clientX * scaleX);
                const y = Math.floor(clientY * scaleY);

                if (x < 0 || x >= oriImageData.width || y < 0 || y >= oriImageData.height) return;

                const idx = (y * oriImageData.width + x) * 4;
                const rOri = oriImageData.data[idx];
                const gOri = oriImageData.data[idx + 1];
                const bOri = oriImageData.data[idx + 2];

                if (clsbInspCoords) clsbInspCoords.textContent = `(X: ${x}, Y: ${y})`;
                if (clsbValOri) clsbValOri.textContent = `R: ${rOri} | G: ${gOri} | B: ${bOri}`;
                if (clsbSwatchOri) clsbSwatchOri.style.background = `rgb(${rOri}, ${gOri}, ${bOri})`;

                const isStegoActive = !!clsbStegoDataUrl && !!stegoImageData;
                const isSimActive = (clsbCurrentMode === 'sim');

                if (isStegoActive) {
                    const rStego = stegoImageData.data[idx];
                    const gStego = stegoImageData.data[idx + 1];
                    const bStego = stegoImageData.data[idx + 2];

                    const dR = rStego - rOri;
                    const dG = gStego - gOri;
                    const dB = bStego - bOri;
                    const hasMod = (dR !== 0 || dG !== 0 || dB !== 0);

                    if (clsbValStego) clsbValStego.textContent = `R: ${rStego} | G: ${gStego} | B: ${bStego}`;
                    if (clsbSwatchStego) clsbSwatchStego.style.background = `rgb(${rStego}, ${gStego}, ${bStego})`;

                    if (clsbValDelta) {
                        const signR = dR > 0 ? `+${dR}` : `${dR}`;
                        const signG = dG > 0 ? `+${dG}` : `${dG}`;
                        const signB = dB > 0 ? `+${dB}` : `${dB}`;
                        clsbValDelta.innerHTML = `<span style="color: ${dR !== 0 ? '#ef4444' : 'var(--text-dim)'}">🔴 ΔR: ${signR}</span> | <span style="color: ${dG !== 0 ? '#10b981' : 'var(--text-dim)'}">🟢 ΔG: ${signG}</span> | <span style="color: ${dB !== 0 ? '#00ffe6' : 'var(--text-dim)'}">🔵 ΔB: ${signB}</span>`;
                    }

                    if (clsbInspStatusBadge) {
                        if (hasMod) {
                            let mods = [];
                            if (dR !== 0) mods.push('R');
                            if (dG !== 0) mods.push('G');
                            if (dB !== 0) mods.push('B');
                            clsbInspStatusBadge.textContent = `Stego Modified [${mods.join('+')}]`;
                            clsbInspStatusBadge.className = 'badge badge-warning';
                        } else {
                            clsbInspStatusBadge.textContent = 'Stego Clean (0 Δ)';
                            clsbInspStatusBadge.className = 'badge badge-success';
                        }
                    }
                } else if (isSimActive && simImageData) {
                    const rSim = simImageData.data[idx];
                    const gSim = simImageData.data[idx + 1];
                    const bSim = simImageData.data[idx + 2];

                    const dR = rSim - rOri;
                    const dG = gSim - gOri;
                    const dB = bSim - bOri;
                    const hasMod = (dR !== 0 || dG !== 0 || dB !== 0);

                    if (clsbValStego) clsbValStego.textContent = `R: ${rSim} | G: ${gSim} | B: ${bSim} (Sim)`;
                    if (clsbSwatchStego) clsbSwatchStego.style.background = `rgb(${rSim}, ${gSim}, ${bSim})`;

                    if (clsbValDelta) {
                        const signR = dR > 0 ? `+${dR}` : `${dR}`;
                        const signG = dG > 0 ? `+${dG}` : `${dG}`;
                        const signB = dB > 0 ? `+${dB}` : `${dB}`;
                        clsbValDelta.innerHTML = `<span style="color: ${dR !== 0 ? '#ef4444' : 'var(--text-dim)'}">🔴 ΔR: ${signR}</span> | <span style="color: ${dG !== 0 ? '#10b981' : 'var(--text-dim)'}">🟢 ΔG: ${signG}</span> | <span style="color: ${dB !== 0 ? '#00ffe6' : 'var(--text-dim)'}">🔵 ΔB: ${signB}</span>`;
                    }

                    if (clsbInspStatusBadge) {
                        clsbInspStatusBadge.textContent = hasMod ? 'Simulated Perturbation' : 'Sim Clean';
                        clsbInspStatusBadge.className = hasMod ? 'badge badge-accent' : 'badge badge-success';
                    }
                } else {
                    // Not embedded yet in Side or Diff view
                    if (clsbValStego) clsbValStego.textContent = 'Awaiting Embed';
                    if (clsbSwatchStego) clsbSwatchStego.style.background = 'transparent';
                    if (clsbValDelta) {
                        clsbValDelta.innerHTML = '<span style="color: var(--text-dim)">ΔR: 0 | ΔG: 0 | ΔB: 0 (No payload embedded yet)</span>';
                    }
                    if (clsbInspStatusBadge) {
                        clsbInspStatusBadge.textContent = 'Clean Carrier (⚪ Awaiting Embed)';
                        clsbInspStatusBadge.className = 'badge';
                    }
                }
            });

            container.addEventListener('mouseleave', () => {
                if (clsbInspCoords) clsbInspCoords.textContent = '(Move cursor over image)';
                if (clsbInspStatusBadge) {
                    clsbInspStatusBadge.textContent = 'Awaiting Hover';
                    clsbInspStatusBadge.className = 'badge';
                }
            });
        }

        attachPixelInspector(viewportCard);

        // ==================== IMAGE INTELLIGENCE & RGB MODIFICATION RATIO LINECHART ====================
        function computeAndRenderImageIntelligence() {
            if (!oriImageData || !clsbCarrierFile) {
                if (clsbIntelRes) clsbIntelRes.textContent = '-- × --';
                if (clsbIntelSize) clsbIntelSize.textContent = '-- KB';
                if (clsbIntelFormat) clsbIntelFormat.textContent = '--';
                if (clsbModR) clsbModR.textContent = '🔴 R Mod: 0.0%';
                if (clsbModG) clsbModG.textContent = '🟢 G Mod: 0.0%';
                if (clsbModB) clsbModB.textContent = '🔵 B Mod: 0.0%';
                if (clsbModL) clsbModL.textContent = '⚪ L Shift: 0.0%';
                if (clsbIntelNearBlack) clsbIntelNearBlack.textContent = '0.00%';
                if (clsbIntelNearWhite) clsbIntelNearWhite.textContent = '0.00%';
                if (clsbIntelRange) clsbIntelRange.textContent = 'Modification Y-Axis: 0% – 100%';
                if (clsbIntelSourceBadge) {
                    clsbIntelSourceBadge.textContent = 'No Carrier Loaded';
                    clsbIntelSourceBadge.style.background = 'var(--bg-subtle-box)';
                    clsbIntelSourceBadge.style.color = 'var(--text-muted)';
                }
                drawHistogramLineChart();
                return;
            }

            const w = oriImageData.width;
            const h = oriImageData.height;
            const totalPx = w * h;

            const fileName = clsbCarrierFile.name || 'carrier.png';
            let ext = fileName.split('.').pop()?.toUpperCase() || 'PNG';
            if (ext === 'JPG') ext = 'JPEG';
            const fileSizeKb = (clsbCarrierFile.size / 1024).toFixed(1);

            if (clsbIntelRes) clsbIntelRes.textContent = `${w} × ${h}`;
            if (clsbIntelSize) clsbIntelSize.textContent = `${fileSizeKb} KB`;
            if (clsbIntelFormat) clsbIntelFormat.textContent = ext;

            // Target modified data: use actual stego image if embedded; otherwise use live matrix noise simulation
            if (!simImageData && !stegoImageData) {
                renderMatrixLiveSimulation();
            }
            const targetModImg = stegoImageData || simImageData;
            const isActualStego = !!stegoImageData;

            if (clsbIntelSourceBadge) {
                if (isActualStego) {
                    clsbIntelSourceBadge.textContent = 'Stego Carrier (Actual Payload)';
                    clsbIntelSourceBadge.style.background = 'rgba(16, 185, 129, 0.2)';
                    clsbIntelSourceBadge.style.color = '#10b981';
                } else {
                    clsbIntelSourceBadge.textContent = 'Live Matrix Simulation';
                    clsbIntelSourceBadge.style.background = 'rgba(2, 132, 199, 0.2)';
                    clsbIntelSourceBadge.style.color = '#38bdf8';
                }
            }

            const srcOri = oriImageData.data;
            const srcMod = targetModImg ? targetModImg.data : srcOri;

            // Compute tone-binned total and modified counts
            const toneTotal = new Uint32Array(256);
            const toneModR = new Uint32Array(256);
            const toneModG = new Uint32Array(256);
            const toneModB = new Uint32Array(256);
            const toneModL = new Uint32Array(256);

            let totalModR = 0, totalModG = 0, totalModB = 0, totalModL = 0;
            let nearBlackTotal = 0, nearBlackMod = 0;
            let nearWhiteTotal = 0, nearWhiteMod = 0;

            const len = totalPx * 4;
            for (let i = 0; i < len; i += 4) {
                const rO = srcOri[i];
                const gO = srcOri[i + 1];
                const bO = srcOri[i + 2];
                const lO = Math.min(255, Math.round(0.299 * rO + 0.587 * gO + 0.114 * bO));

                toneTotal[lO]++;
                if (lO < 14) nearBlackTotal++;
                if (lO > 242) nearWhiteTotal++;

                const rM = srcMod[i];
                const gM = srcMod[i + 1];
                const bM = srcMod[i + 2];
                const lM = Math.min(255, Math.round(0.299 * rM + 0.587 * gM + 0.114 * bM));

                const dR = (rM !== rO);
                const dG = (gM !== gO);
                const dB = (bM !== bO);
                const dL = (Math.abs(lM - lO) >= 1);

                if (dR) { toneModR[lO]++; totalModR++; }
                if (dG) { toneModG[lO]++; totalModG++; }
                if (dB) { toneModB[lO]++; totalModB++; }
                if (dL) { toneModL[lO]++; totalModL++; }

                if (dR || dG || dB) {
                    if (lO < 14) nearBlackMod++;
                    if (lO > 242) nearWhiteMod++;
                }
            }

            const pctR = (totalModR / totalPx) * 100;
            const pctG = (totalModG / totalPx) * 100;
            const pctB = (totalModB / totalPx) * 100;
            const pctL = (totalModL / totalPx) * 100;

            if (clsbModR) clsbModR.textContent = `🔴 R Mod: ${pctR.toFixed(1)}%`;
            if (clsbModG) clsbModG.textContent = `🟢 G Mod: ${pctG.toFixed(1)}%`;
            if (clsbModB) clsbModB.textContent = `🔵 B Mod: ${pctB.toFixed(1)}%`;
            if (clsbModL) clsbModL.textContent = `⚪ L Shift: ${pctL.toFixed(1)}%`;

            const nearBlackRatio = nearBlackTotal > 0 ? ((nearBlackMod / nearBlackTotal) * 100).toFixed(2) : '0.00';
            const nearWhiteRatio = nearWhiteTotal > 0 ? ((nearWhiteMod / nearWhiteTotal) * 100).toFixed(2) : '0.00';

            if (clsbIntelNearBlack) clsbIntelNearBlack.textContent = `${nearBlackRatio}%`;
            if (clsbIntelNearWhite) clsbIntelNearWhite.textContent = `${nearWhiteRatio}%`;

            // Compute modification ratio curves (0% to 100%) for each tone
            const ratioCurveR = new Float32Array(256);
            const ratioCurveG = new Float32Array(256);
            const ratioCurveB = new Float32Array(256);
            const ratioCurveL = new Float32Array(256);

            let peakRatio = 0;
            for (let t = 0; t < 256; t++) {
                const count = toneTotal[t];
                if (count > 0) {
                    ratioCurveR[t] = (toneModR[t] / count) * 100;
                    ratioCurveG[t] = (toneModG[t] / count) * 100;
                    ratioCurveB[t] = (toneModB[t] / count) * 100;
                    ratioCurveL[t] = (toneModL[t] / count) * 100;
                    const maxLocal = Math.max(ratioCurveR[t], ratioCurveG[t], ratioCurveB[t], ratioCurveL[t]);
                    if (maxLocal > peakRatio) peakRatio = maxLocal;
                } else {
                    ratioCurveR[t] = 0;
                    ratioCurveG[t] = 0;
                    ratioCurveB[t] = 0;
                    ratioCurveL[t] = 0;
                }
            }

            // Determine dynamic upper bound for Y-axis (between 10% and 100%)
            let maxY = 100;
            if (peakRatio <= 5) maxY = 10;
            else if (peakRatio <= 25) maxY = 30;
            else if (peakRatio <= 50) maxY = 60;
            else maxY = 100;

            if (clsbIntelRange) clsbIntelRange.textContent = `Modification Y-Axis: 0% – ${maxY}%`;

            lastIntelStats = {
                resolution: `${w} × ${h}`,
                fileSize: `${fileSizeKb} KB`,
                container: ext,
                totalPx,
                isActualStego,
                pctR, pctG, pctB, pctL,
                nearBlackRatio, nearWhiteRatio,
                ratioCurveR, ratioCurveG, ratioCurveB, ratioCurveL,
                toneTotal,
                toneModR, toneModG, toneModB, toneModL,
                maxY
            };

            drawHistogramLineChart();
        }

        function drawHistogramLineChart() {
            if (!clsbIntelCanvas) return;
            const canvas = clsbIntelCanvas;
            const rect = canvas.getBoundingClientRect();
            const dpr = window.devicePixelRatio || 1;
            const width = Math.max(10, Math.floor(rect.width || canvas.clientWidth || 360));
            const height = Math.max(10, Math.floor(rect.height || canvas.clientHeight || 118));

            canvas.width = width * dpr;
            canvas.height = height * dpr;
            const ctx = canvas.getContext('2d');
            ctx.scale(dpr, dpr);

            // Determine active light vs dark mode
            const isLight = (chartTheme === 'light');

            // Apply container wrap styling
            if (clsbIntelChartWrap) {
                clsbIntelChartWrap.style.background = isLight ? '#ffffff' : '#070d17';
                clsbIntelChartWrap.style.borderColor = isLight ? '#cbd5e1' : 'var(--border-color)';
            }
            if (btnClsbIntelTheme) {
                btnClsbIntelTheme.innerHTML = isLight ? '☀️ Light Mode' : '🌙 Dark Mode';
                btnClsbIntelTheme.style.background = isLight ? '#f1f5f9' : 'transparent';
                btnClsbIntelTheme.style.color = isLight ? '#0f172a' : 'var(--text-primary)';
            }

            ctx.clearRect(0, 0, width, height);

            // Draw gridlines
            const gridColor = isLight ? 'rgba(0, 0, 0, 0.07)' : 'rgba(255, 255, 255, 0.06)';
            const textColor = isLight ? '#64748b' : '#64748b';
            ctx.strokeStyle = gridColor;
            ctx.lineWidth = 1;

            // Vertical quarter-tone guidelines (64, 128, 192)
            [0.25, 0.5, 0.75].forEach(pct => {
                const x = Math.round(pct * width);
                ctx.beginPath();
                ctx.moveTo(x, 0);
                ctx.lineTo(x, height);
                ctx.stroke();
            });

            // Horizontal percentage lines (0%, 50%, 100%)
            const maxY = (lastIntelStats && lastIntelStats.maxY) ? lastIntelStats.maxY : 100;
            [0.25, 0.5, 0.75].forEach(pct => {
                const y = Math.round(pct * height);
                ctx.beginPath();
                ctx.moveTo(0, y);
                ctx.lineTo(width, y);
                ctx.stroke();
            });

            // Draw Y-axis guide label
            ctx.font = '9px monospace';
            ctx.fillStyle = textColor;
            ctx.fillText(`${maxY}%`, 4, 11);
            ctx.fillText(`${Math.round(maxY / 2)}%`, 4, Math.round(height * 0.5) - 2);
            ctx.fillText('0%', 4, height - 3);

            if (!lastIntelStats || !lastIntelStats.ratioCurveR) return;

            const curveR = lastIntelStats.ratioCurveR;
            const curveG = lastIntelStats.ratioCurveG;
            const curveB = lastIntelStats.ratioCurveB;
            const curveL = lastIntelStats.ratioCurveL;

            // Palettes based on dark/light mode
            const colR = isLight ? '#dc2626' : '#ef4444';
            const fillR = isLight ? 'rgba(220, 38, 38, 0.12)' : 'rgba(239, 68, 68, 0.15)';

            const colG = isLight ? '#059669' : '#10b981';
            const fillG = isLight ? 'rgba(5, 150, 105, 0.12)' : 'rgba(16, 185, 129, 0.15)';

            const colB = isLight ? '#0284c7' : '#00ffe6';
            const fillB = isLight ? 'rgba(2, 132, 199, 0.12)' : 'rgba(0, 255, 230, 0.15)';

            const colL = isLight ? '#475569' : '#f8fafc';
            const fillL = isLight ? 'rgba(71, 85, 105, 0.08)' : 'rgba(248, 250, 252, 0.08)';

            function drawCurve(rCurve, strokeColor, fillColor, lineWidth) {
                if (!rCurve) return;
                ctx.beginPath();
                ctx.moveTo(0, height);

                for (let i = 0; i < 256; i++) {
                    const x = (i / 255) * width;
                    const val = Math.max(0, Math.min(maxY, rCurve[i]));
                    const y = height - ((val / maxY) * (height - 8)) - 2;
                    ctx.lineTo(x, y);
                }
                ctx.lineTo(width, height);
                ctx.closePath();

                if (fillColor) {
                    ctx.fillStyle = fillColor;
                    ctx.fill();
                }

                ctx.beginPath();
                for (let i = 0; i < 256; i++) {
                    const x = (i / 255) * width;
                    const val = Math.max(0, Math.min(maxY, rCurve[i]));
                    const y = height - ((val / maxY) * (height - 8)) - 2;
                    if (i === 0) ctx.moveTo(x, y);
                    else ctx.lineTo(x, y);
                }
                ctx.strokeStyle = strokeColor;
                ctx.lineWidth = lineWidth || 1.4;
                ctx.stroke();
            }

            ctx.save();
            ctx.globalCompositeOperation = isLight ? 'multiply' : 'screen';

            if (activeHistChannel === 'all' || activeHistChannel === 'r') {
                drawCurve(curveR, colR, fillR, activeHistChannel === 'r' ? 2.2 : 1.3);
            }
            if (activeHistChannel === 'all' || activeHistChannel === 'g') {
                drawCurve(curveG, colG, fillG, activeHistChannel === 'g' ? 2.2 : 1.3);
            }
            if (activeHistChannel === 'all' || activeHistChannel === 'b') {
                drawCurve(curveB, colB, fillB, activeHistChannel === 'b' ? 2.2 : 1.3);
            }
            if (activeHistChannel === 'all' || activeHistChannel === 'l') {
                drawCurve(curveL, colL, fillL, activeHistChannel === 'l' ? 2.2 : 1.3);
            }

            ctx.restore();
        }

        // Dark/Light Theme Toggle Click
        btnClsbIntelTheme?.addEventListener('click', () => {
            chartTheme = (chartTheme === 'dark') ? 'light' : 'dark';
            drawHistogramLineChart();
        });

        // Automatically sync with global theme changes
        const themeObserver = new MutationObserver(() => {
            const currentGlobal = (document.documentElement.getAttribute('data-theme') === 'light') ? 'light' : 'dark';
            if (chartTheme !== currentGlobal) {
                chartTheme = currentGlobal;
                drawHistogramLineChart();
            }
        });
        themeObserver.observe(document.documentElement, { attributes: true, attributeFilter: ['data-theme'] });

        // Canvas interactive hover for granular tone level breakdown
        clsbIntelCanvas?.addEventListener('mousemove', (e) => {
            if (!lastIntelStats || !lastIntelStats.ratioCurveR) return;
            const rect = clsbIntelCanvas.getBoundingClientRect();
            if (rect.width <= 0) return;
            const x = Math.max(0, Math.min(rect.width, e.clientX - rect.left));
            const tone = Math.max(0, Math.min(255, Math.floor((x / rect.width) * 256)));

            const rPct = (lastIntelStats.ratioCurveR[tone] || 0).toFixed(1);
            const gPct = (lastIntelStats.ratioCurveG[tone] || 0).toFixed(1);
            const bPct = (lastIntelStats.ratioCurveB[tone] || 0).toFixed(1);
            const lPct = (lastIntelStats.ratioCurveL[tone] || 0).toFixed(1);
            const totalInTone = (lastIntelStats.toneTotal[tone] || 0).toLocaleString();

            const isLight = (chartTheme === 'light');

            if (clsbIntelHoverBadge) {
                clsbIntelHoverBadge.style.display = 'block';
                clsbIntelHoverBadge.style.background = isLight ? 'rgba(255, 255, 255, 0.95)' : 'rgba(15, 23, 42, 0.9)';
                clsbIntelHoverBadge.style.color = isLight ? '#0f172a' : '#f8fafc';
                clsbIntelHoverBadge.style.borderColor = isLight ? '#cbd5e1' : 'rgba(255, 255, 255, 0.15)';
                clsbIntelHoverBadge.style.boxShadow = isLight ? '0 4px 12px rgba(0,0,0,0.12)' : '0 4px 12px rgba(0,0,0,0.5)';

                clsbIntelHoverBadge.innerHTML = `Tone <strong>#${tone}</strong> (${totalInTone} px) | <span style="color:${isLight ? '#dc2626' : '#ef4444'}">R: ${rPct}%</span> <span style="color:${isLight ? '#059669' : '#10b981'}">G: ${gPct}%</span> <span style="color:${isLight ? '#0284c7' : '#00ffe6'}">B: ${bPct}%</span> <span style="color:${isLight ? '#475569' : '#f8fafc'}">L: ${lPct}%</span>`;
            }

            drawHistogramLineChart();
            const ctx = clsbIntelCanvas.getContext('2d');
            const dpr = window.devicePixelRatio || 1;
            ctx.save();
            ctx.scale(dpr, dpr);
            ctx.strokeStyle = isLight ? 'rgba(0, 0, 0, 0.45)' : 'rgba(255, 255, 255, 0.45)';
            ctx.setLineDash([3, 3]);
            ctx.beginPath();
            ctx.moveTo(x, 0);
            ctx.lineTo(x, rect.height);
            ctx.stroke();
            ctx.restore();
        });

        clsbIntelCanvas?.addEventListener('mouseleave', () => {
            if (clsbIntelHoverBadge) clsbIntelHoverBadge.style.display = 'none';
            if (lastIntelStats) {
                drawHistogramLineChart();
            }
        });

        // Channel filter toggle clicks
        clsbIntelChBtns.forEach(btn => {
            btn.addEventListener('click', () => {
                clsbIntelChBtns.forEach(b => b.classList.remove('active'));
                btn.classList.add('active');
                activeHistChannel = btn.dataset.ch;
                if (lastIntelStats) {
                    drawHistogramLineChart();
                }
            });
        });

        // Copy Forensic Evidence Report
        btnClsbCopyIntel?.addEventListener('click', async () => {
            if (!lastIntelStats) {
                showToast('No image intelligence loaded to copy.', 'warning');
                return;
            }
            const sourceTitle = lastIntelStats.isActualStego ? 'STEGO CARRIER' : 'LIVE MATRIX SIMULATION';
            const text = [
                `IMAGE INTELLIGENCE — Evidence Overview (${sourceTitle})`,
                `----------------------------------------`,
                `Resolution:          ${lastIntelStats.resolution}`,
                `File Size:           ${lastIntelStats.fileSize}`,
                `Container:           ${lastIntelStats.container}`,
                `Overall RGB Mod Ratio:`,
                `  🔴 Red Channel:    ${lastIntelStats.pctR.toFixed(2)}%`,
                `  🟢 Green Channel:  ${lastIntelStats.pctG.toFixed(2)}%`,
                `  🔵 Blue Channel:   ${lastIntelStats.pctB.toFixed(2)}%`,
                `  ⚪ Luminance Shift:${lastIntelStats.pctL.toFixed(2)}%`,
                `Extreme Tone Modifications:`,
                `  Near-Black (<14):  ${lastIntelStats.nearBlackRatio}%`,
                `  Near-White (>242):  ${lastIntelStats.nearWhiteRatio}%`,
                `Sampled Total Pixels: ${lastIntelStats.totalPx.toLocaleString()} px`,
                `----------------------------------------`
            ].join('\n');

            try {
                await navigator.clipboard.writeText(text);
                showToast('📋 Evidence overview copied to clipboard!', 'success');
            } catch {
                showToast('Clipboard access denied.', 'error');
            }
        });

        window.addEventListener('resize', () => {
            if (lastIntelStats) {
                drawHistogramLineChart();
            }
        });

        function applyPreset(presetKey) {
            const p = presets[presetKey];
            if (!p) return;

            ['R', 'G', 'B'].forEach(ch => {
                const activeBits = p[ch] || [];
                for (let b = 0; b <= 3; b++) {
                    const chk = document.getElementById(`clsb-${ch.toLowerCase()}-${b}`);
                    if (chk) {
                        chk.checked = activeBits.includes(b);
                    }
                }
            });

            presetButtons.forEach(btn => {
                btn.classList.toggle('active', btn.dataset.preset === presetKey);
            });

            updateMatrixDisplay();
        }

        let clsbCapDebounceTimer = null;
        function updateCapacityBudget(totalBitsPerPixel) {
            const cfg = getClsbConfig();
            if (totalBitsPerPixel === undefined) {
                totalBitsPerPixel = cfg.BitsR.length + cfg.BitsG.length + cfg.BitsB.length;
            }
            const roi = getClsbRoiParams();

            // Client-side quick calculation
            let activePixels = 0;
            if (clsbCarrierImage && clsbCarrierImage.width > 0) {
                const totalPixels = clsbCarrierImage.width * clsbCarrierImage.height;
                if (roi.mode === 'manual' && roi.w > 0 && roi.h > 0) {
                    activePixels = Math.min(roi.w, clsbCarrierImage.width) * Math.min(roi.h, clsbCarrierImage.height);
                } else if (roi.mode === 'ai') {
                    activePixels = Math.floor(totalPixels * 0.35); // Initial estimate
                } else {
                    activePixels = totalPixels;
                }
            }

            let maxBytes = Math.max(0, Math.floor((activePixels * totalBitsPerPixel) / 8) - 12);
            if (clsbTotalCapBadge) {
                clsbTotalCapBadge.textContent = formatBytes(maxBytes);
            }

            // Update live ROI size badge
            const roiSizeBadge = document.getElementById('clsb-roi-size-badge');
            if (roiSizeBadge) {
                if (roi.mode === 'manual' && roi.w > 0 && roi.h > 0) {
                    let cov = 0;
                    if (clsbCarrierImage && clsbCarrierImage.width > 0) {
                        cov = ((roi.w * roi.h) / (clsbCarrierImage.width * clsbCarrierImage.height)) * 100;
                    }
                    roiSizeBadge.textContent = `${roi.w} × ${roi.h} px (${cov.toFixed(1)}%)`;
                } else if (roi.mode === 'ai') {
                    roiSizeBadge.textContent = '🤖 AI Silhouette';
                } else {
                    roiSizeBadge.textContent = '100% Full Cover';
                }
            }

            const msg = clsbSecretInput?.value || '';
            const msgBytes = new TextEncoder().encode(msg).length;
            const logoBytes = clsbLogoFile ? clsbLogoFile.size : 0;
            const pwd = clsbPasswordInput?.value || '';
            const overhead = (clsbLogoFile ? 8 : 0) + (pwd ? 28 : 0);
            const payloadBytes = (msgBytes > 0 || logoBytes > 0) ? (msgBytes + logoBytes + overhead) : 0;

            let percent = 0;
            if (maxBytes > 0 && payloadBytes > 0) {
                percent = (payloadBytes / maxBytes) * 100;
            }

            if (clsbUsageText) {
                clsbUsageText.textContent = `${formatBytes(payloadBytes)} / ${formatBytes(maxBytes)} (${percent.toFixed(1)}%)`;
            }

            if (clsbUsageBar) {
                clsbUsageBar.style.width = `${Math.min(percent, 100)}%`;
                clsbUsageBar.style.background = (percent > 100) ? '#ef4444' : 'linear-gradient(90deg, #0284c7, #00ffe6)';
            }

            // Asynchronous exact server capacity calculation
            if (clsbCarrierFile) {
                clearTimeout(clsbCapDebounceTimer);
                clsbCapDebounceTimer = setTimeout(async () => {
                    try {
                        const fd = new FormData();
                        fd.append('file', clsbCarrierFile);
                        fd.append('configJson', JSON.stringify(cfg));
                        fd.append('roiMode', roi.mode);
                        fd.append('roiX', roi.x);
                        fd.append('roiY', roi.y);
                        fd.append('roiWidth', roi.w);
                        fd.append('roiHeight', roi.h);

                        const res = await fetch('/api/stego/custom-lsb/capacity', { method: 'POST', body: fd });
                        if (res.ok) {
                            const data = await res.json();
                            if (data.success) {
                                const exactCap = Math.max(0, data.capacityBytes - 12);
                                if (clsbTotalCapBadge) clsbTotalCapBadge.textContent = formatBytes(exactCap);
                                if (clsbRoiStatusBadge && data.roiPercent !== undefined) {
                                    if (roi.mode === 'full') clsbRoiStatusBadge.textContent = 'Full Carrier (100%)';
                                    else if (roi.mode === 'manual') clsbRoiStatusBadge.textContent = `Manual Box (${data.roiPercent}%)`;
                                    else if (roi.mode === 'ai') clsbRoiStatusBadge.textContent = `AI Silhouette (${data.roiPercent}%)`;
                                }
                                if (exactCap > 0 && payloadBytes > 0) {
                                    const p = (payloadBytes / exactCap) * 100;
                                    if (clsbUsageText) clsbUsageText.textContent = `${formatBytes(payloadBytes)} / ${formatBytes(exactCap)} (${p.toFixed(1)}%)`;
                                    if (clsbUsageBar) {
                                        clsbUsageBar.style.width = `${Math.min(p, 100)}%`;
                                        clsbUsageBar.style.background = (p > 100) ? '#ef4444' : 'linear-gradient(90deg, #0284c7, #00ffe6)';
                                    }
                                }
                            }
                        }
                    } catch { }
                }, 300);
            }
        }

        // Matrix Checkbox Listeners
        bitCheckboxes.forEach(chk => {
            chk.addEventListener('change', () => {
                presetButtons.forEach(btn => btn.classList.remove('active'));
                updateMatrixDisplay();
            });
        });

        // Master Channel Checkbox Listeners
        Object.entries(masterCheckboxes).forEach(([ch, masterEl]) => {
            if (!masterEl) return;
            masterEl.addEventListener('change', () => {
                const targetState = masterEl.checked;
                for (let b = 0; b <= 3; b++) {
                    const chk = document.getElementById(`clsb-${ch.toLowerCase()}-${b}`);
                    if (chk) {
                        chk.checked = targetState ? (b === 0) : false;
                    }
                }
                presetButtons.forEach(btn => btn.classList.remove('active'));
                updateMatrixDisplay();
            });
        });

        // Preset Button Listeners
        presetButtons.forEach(btn => {
            btn.addEventListener('click', () => {
                applyPreset(btn.dataset.preset);
            });
        });

        // Reset Button
        btnClsbReset?.addEventListener('click', () => {
            applyPreset('balanced');
            if (clsbSecretInput) clsbSecretInput.value = '';
            if (clsbPasswordInput) clsbPasswordInput.value = '';
            if (clsbExtractResultBox) clsbExtractResultBox.style.display = 'none';
            showToast('Matrix reset to Balanced (4 bpp) preset.', 'info');
        });

        // Payload Input Listeners
        clsbSecretInput?.addEventListener('input', () => updateCapacityBudget());
        clsbPasswordInput?.addEventListener('input', () => updateCapacityBudget());

        // Carrier File Handling with Mobile Camera EXIF Normalization
        function handleClsbCarrierFile(file) {
            if (!file) return;

            const reader = new FileReader();
            reader.onload = (e) => {
                const rawDataUrl = e.target.result;
                const img = new Image();
                img.onload = () => {
                    // Mobile Camera & High-Res Normalization:
                    // 1. Bake EXIF orientation into actual pixel grid (prevents 90-degree shift / mismatch)
                    // 2. Standardize color space to clean sRGB (prevents Display-P3 / CMYK green tint corruption)
                    // 3. Gracefully cap max dimension to 2048px (prevents iOS/Android canvas memory crashes)
                    let w = img.naturalWidth || img.width;
                    let h = img.naturalHeight || img.height;
                    const maxDim = 2048;
                    if (w > maxDim || h > maxDim) {
                        if (w > h) {
                            h = Math.round((h * maxDim) / w);
                            w = maxDim;
                        } else {
                            w = Math.round((w * maxDim) / h);
                            h = maxDim;
                        }
                    }

                    const normCanvas = document.createElement('canvas');
                    normCanvas.width = w;
                    normCanvas.height = h;
                    const normCtx = normCanvas.getContext('2d');
                    normCtx.drawImage(img, 0, 0, w, h);

                    clsbCarrierDataUrl = normCanvas.toDataURL('image/png');
                    normCanvas.toBlob((blob) => {
                        if (blob) {
                            clsbCarrierFile = new File([blob], file.name.replace(/\.[^/.]+$/, "") + ".png", { type: 'image/png' });
                        } else {
                            clsbCarrierFile = file;
                        }
                    }, 'image/png');

                    clsbCarrierImage = { width: w, height: h };
                    if (clsbImgThumb) clsbImgThumb.src = clsbCarrierDataUrl;
                    if (clsbDropzoneContent) clsbDropzoneContent.style.display = 'none';
                    if (clsbImgPreviewBox) clsbImgPreviewBox.style.display = 'block';
                    if (clsbImgDimensions) {
                        clsbImgDimensions.textContent = `${w} × ${h} px (${(w * h / 1000000).toFixed(2)} MP)`;
                    }
                    if (clsbImageBadge) {
                        clsbImageBadge.textContent = `${w}×${h} Ready`;
                        clsbImageBadge.style.background = 'rgba(16, 185, 129, 0.2)';
                        clsbImageBadge.style.color = '#10b981';
                    }

                    // Cache original imageData for 0ms pixel inspection
                    offCanvasOri.width = w;
                    offCanvasOri.height = h;
                    offCtxOri.drawImage(normCanvas, 0, 0);
                    oriImageData = offCtxOri.getImageData(0, 0, w, h);

                    // Setup ROI Canvas
                    if (clsbRoiCanvas) {
                        clsbRoiCanvas.width = w;
                        clsbRoiCanvas.height = h;
                        clsbRoiCanvas.style.display = 'block';
                    }
                    if (clsbRoiCanvasPh) clsbRoiCanvasPh.style.display = 'none';

                    // Reset stego side view to awaiting state
                    if (clsbSideImgStego) clsbSideImgStego.style.display = 'none';
                    if (clsbSideStegoPh) clsbSideStegoPh.style.display = 'flex';
                    if (clsbSideBppBadge) {
                        clsbSideBppBadge.textContent = '⚪ Awaiting Embed';
                        clsbSideBppBadge.style.background = 'var(--bg-subtle-box)';
                        clsbSideBppBadge.style.color = 'var(--text-muted)';
                    }
                    if (clsbStegoTitle) clsbStegoTitle.textContent = 'Stego Carrier Output';

                    // Reset previous stego state
                    clsbStegoDataUrl = null;
                    clsbDiffDataUrl = null;
                    clsbStegoFile = null;
                    stegoImageData = null;
                    clsbAiOverlayImage = null;
                    if (clsbAiStatusText) {
                        clsbAiStatusText.textContent = 'YOLOv8 Ready';
                        clsbAiStatusText.className = 'badge';
                    }

                    // Initialize ROI bounding box defaults to center half if default
                    if (clsbRoiW && clsbRoiH && (parseInt(clsbRoiW.value) === 200 || parseInt(clsbRoiW.value) <= 1)) {
                        if (clsbRoiX) clsbRoiX.value = Math.floor(w / 4);
                        if (clsbRoiY) clsbRoiY.value = Math.floor(h / 4);
                        clsbRoiW.value = Math.floor(w / 2);
                        clsbRoiH.value = Math.floor(h / 2);
                    }

                    redrawClsbRoiCanvas();
                    updateMatrixDisplay();
                    switchViewMode(clsbCurrentMode);

                    if (clsbRoiMode === 'ai') {
                        runClsbAiDetection();
                    }

                    // Compute & Render Initial Image Intelligence
                    computeAndRenderImageIntelligence();

                    if (btnClsbDownloadCarrier) btnClsbDownloadCarrier.style.display = 'inline-flex';

                    showToast(`📸 Carrier loaded: ${w}×${h} px`, 'success');
                };
                img.src = rawDataUrl;
            };
            reader.readAsDataURL(file);
        }

        clsbDropzone?.addEventListener('click', () => clsbFileInput?.click());
        clsbFileInput?.addEventListener('change', () => {
            if (clsbFileInput.files && clsbFileInput.files[0]) {
                handleClsbCarrierFile(clsbFileInput.files[0]);
            }
        });

        clsbDropzone?.addEventListener('dragover', (e) => {
            e.preventDefault();
            clsbDropzone.classList.add('drag-over');
        });
        clsbDropzone?.addEventListener('dragleave', () => {
            clsbDropzone.classList.remove('drag-over');
        });
        clsbDropzone?.addEventListener('drop', (e) => {
            e.preventDefault();
            clsbDropzone.classList.remove('drag-over');
            if (e.dataTransfer.files && e.dataTransfer.files[0]) {
                handleClsbCarrierFile(e.dataTransfer.files[0]);
            }
        });

        // Sample Carrier Generator
        btnClsbSampleCarrier?.addEventListener('click', () => {
            const canvas = document.createElement('canvas');
            canvas.width = 512;
            canvas.height = 512;
            const ctx = canvas.getContext('2d');

            const grad = ctx.createLinearGradient(0, 0, 512, 512);
            grad.addColorStop(0, '#0a192f');
            grad.addColorStop(0.5, '#1e293b');
            grad.addColorStop(1, '#0f172a');
            ctx.fillStyle = grad;
            ctx.fillRect(0, 0, 512, 512);

            ctx.strokeStyle = 'rgba(14, 165, 233, 0.15)';
            ctx.lineWidth = 1;
            for (let i = 0; i < 512; i += 32) {
                ctx.beginPath();
                ctx.moveTo(i, 0);
                ctx.lineTo(i, 512);
                ctx.stroke();
                ctx.beginPath();
                ctx.moveTo(0, i);
                ctx.lineTo(512, i);
                ctx.stroke();
            }

            ctx.strokeStyle = 'rgba(0, 255, 230, 0.4)';
            ctx.lineWidth = 2;
            ctx.beginPath();
            ctx.arc(256, 256, 120, 0, Math.PI * 2);
            ctx.stroke();

            ctx.strokeStyle = 'rgba(14, 165, 233, 0.5)';
            ctx.beginPath();
            ctx.arc(256, 256, 80, 0, Math.PI * 2);
            ctx.stroke();

            ctx.font = 'bold 20px "Segoe UI", sans-serif';
            ctx.fillStyle = '#f8fafc';
            ctx.textAlign = 'center';
            ctx.fillText('KXBIT FORENSIC LAB', 256, 248);

            ctx.font = '12px "Segoe UI", sans-serif';
            ctx.fillStyle = '#00ffe6';
            ctx.fillText('CUSTOM LSB CARRIER (512x512)', 256, 275);

            canvas.toBlob(blob => {
                if (blob) {
                    const sampleFile = new File([blob], 'sample_carrier.png', { type: 'image/png' });
                    handleClsbCarrierFile(sampleFile);
                }
            }, 'image/png');
        });

        // 🔒 Embed Custom LSB
        btnClsbEmbed?.addEventListener('click', async () => {
            if (!clsbCarrierFile) {
                showToast('Please upload or generate a carrier image first.', 'warning');
                return;
            }

            const message = clsbSecretInput?.value.trim() || '';
            if (!message && !clsbLogoFile) {
                showToast('Please enter a secret message or attach a secret logo to embed.', 'warning');
                clsbSecretInput?.focus();
                return;
            }

            const config = getClsbConfig();
            const totalBits = config.BitsR.length + config.BitsG.length + config.BitsB.length;
            if (totalBits === 0) {
                showToast('Please select at least one bit plane in the RGB matrix.', 'warning');
                return;
            }

            const password = clsbPasswordInput?.value.trim() || '';

            const originalBtnText = btnClsbEmbed.innerHTML;
            btnClsbEmbed.disabled = true;
            btnClsbEmbed.innerHTML = '<span class="loading-spinner"></span> Embedding into Bit-Planes...';
            if (clsbAnalysisStatus) clsbAnalysisStatus.textContent = 'Embedding...';

            try {
                const formData = new FormData();
                formData.append('file', clsbCarrierFile);
                formData.append('message', message);
                formData.append('configJson', JSON.stringify(config));
                if (password) formData.append('password', password);

                const roi = getClsbRoiParams();
                formData.append('roiMode', roi.mode);
                formData.append('roiX', roi.x);
                formData.append('roiY', roi.y);
                formData.append('roiWidth', roi.w);
                formData.append('roiHeight', roi.h);

                if (clsbLogoFile) {
                    formData.append('logoFile', clsbLogoFile);
                }

                const res = await fetch('/api/stego/custom-lsb/embed', {
                    method: 'POST',
                    body: formData
                });

                const data = await res.json();
                if (!res.ok || !data.success) {
                    throw new Error(data.errorMessage || data.message || 'Custom LSB embedding failed on server.');
                }

                if (clsbMetricPsnr) clsbMetricPsnr.textContent = `${data.psnr.toFixed(2)} dB`;
                if (clsbPsnrBadge) {
                    if (data.psnr >= 60) {
                        clsbPsnrBadge.textContent = 'Ultra Stealth';
                        clsbPsnrBadge.className = 'badge badge-success';
                    } else if (data.psnr >= 45) {
                        clsbPsnrBadge.textContent = 'High Fidelity';
                        clsbPsnrBadge.className = 'badge badge-accent';
                    } else {
                        clsbPsnrBadge.textContent = 'Subtle Noise';
                        clsbPsnrBadge.className = 'badge badge-warning';
                    }
                }
                if (clsbMetricMse) clsbMetricMse.textContent = data.mse.toFixed(4);
                if (clsbMetricModified) clsbMetricModified.textContent = data.modifiedPixels.toLocaleString();
                if (clsbMetricModpct) clsbMetricModpct.textContent = `${data.modifiedPercent.toFixed(2)}% of frame`;
                if (clsbMetricPayload) clsbMetricPayload.textContent = formatBytes(data.payloadBytesUsed);
                if (clsbMetricUsage) clsbMetricUsage.textContent = `${data.usagePercent.toFixed(1)}% budget`;
                if (clsbAnalysisStatus) {
                    clsbAnalysisStatus.textContent = 'Generated';
                    clsbAnalysisStatus.className = 'badge badge-success';
                }

                clsbStegoDataUrl = data.stegoImageBase64;
                clsbDiffDataUrl = data.diffHeatmapBase64;
                const stegoBlob = dataUrlToBlob(clsbStegoDataUrl);
                if (stegoBlob) {
                    clsbStegoFile = new File([stegoBlob], 'stego_custom_lsb.png', { type: 'image/png' });
                }

                // Cache stego imageData for pixel-level RGB delta inspector
                const stegoImg = new Image();
                stegoImg.onload = () => {
                    offCanvasStego.width = stegoImg.naturalWidth;
                    offCanvasStego.height = stegoImg.naturalHeight;
                    offCtxStego.drawImage(stegoImg, 0, 0);
                    stegoImageData = offCtxStego.getImageData(0, 0, stegoImg.naturalWidth, stegoImg.naturalHeight);

                    computeAndRenderImageIntelligence();
                };
                stegoImg.src = clsbStegoDataUrl;

                // Update Viewport sources
                if (clsbSideImgStego) {
                    clsbSideImgStego.src = clsbStegoDataUrl;
                    clsbSideImgStego.style.display = 'block';
                }
                if (clsbSideStegoPh) clsbSideStegoPh.style.display = 'none';
                if (clsbSideBppBadge) {
                    clsbSideBppBadge.textContent = `Stego Ready (${data.bitsPerPixel} bpp)`;
                    clsbSideBppBadge.style.background = 'rgba(16, 185, 129, 0.2)';
                    clsbSideBppBadge.style.color = '#10b981';
                }
                if (clsbStegoTitle) clsbStegoTitle.textContent = 'Stego Carrier (Payload Embedded)';
                if (clsbPreviewDiff) clsbPreviewDiff.src = clsbDiffDataUrl;

                if (btnClsbDownload) btnClsbDownload.style.display = 'inline-flex';
                if (btnClsbSendComparator) btnClsbSendComparator.style.display = 'inline-flex';
                state.lastClsbCarrierFile = clsbCarrierFile;
                state.lastClsbStegoFile = clsbStegoFile;

                renderClsbDiffHeatmap();
                switchViewMode(clsbCurrentMode === 'sim' ? 'side' : clsbCurrentMode);

                const logoNote = data.hasLogo ? ' + Attached Logo' : '';
                showToast(`✨ Custom LSB embedded${logoNote}! PSNR: ${data.psnr.toFixed(2)} dB, Slots: ${data.bitsPerPixel} bpp`, 'success');
            } catch (err) {
                console.error('Custom LSB Embed error:', err);
                showToast(`Embedding Error: ${err.message}`, 'error');
                if (clsbAnalysisStatus) clsbAnalysisStatus.textContent = 'Error';
            } finally {
                btnClsbEmbed.disabled = false;
                btnClsbEmbed.innerHTML = originalBtnText;
            }
        });

        // 🔍 Extract Secret
        btnClsbExtract?.addEventListener('click', async () => {
            const targetFile = clsbStegoFile || clsbCarrierFile;
            if (!targetFile) {
                showToast('Please provide an image containing custom LSB data.', 'warning');
                return;
            }

            const config = getClsbConfig();
            const totalBits = config.BitsR.length + config.BitsG.length + config.BitsB.length;
            if (totalBits === 0) {
                showToast('Please select the bit plane matrix matching the stego image.', 'warning');
                return;
            }

            const password = clsbPasswordInput?.value.trim() || '';

            const originalBtnText = btnClsbExtract.innerHTML;
            btnClsbExtract.disabled = true;
            btnClsbExtract.innerHTML = '<span class="loading-spinner"></span> Extracting Bits...';

            try {
                const formData = new FormData();
                formData.append('file', targetFile);
                formData.append('configJson', JSON.stringify(config));
                if (password) formData.append('password', password);

                const roi = getClsbRoiParams();
                formData.append('roiMode', roi.mode);
                formData.append('roiX', roi.x);
                formData.append('roiY', roi.y);
                formData.append('roiWidth', roi.w);
                formData.append('roiHeight', roi.h);

                const res = await fetch('/api/stego/custom-lsb/extract', {
                    method: 'POST',
                    body: formData
                });

                const data = await res.json();
                if (!res.ok || !data.success) {
                    throw new Error(data.errorMessage || data.message || 'Extraction failed. Make sure bit planes, ROI, and password match.');
                }

                if (clsbExtractResultBox) clsbExtractResultBox.style.display = 'block';
                if (clsbExtractedText) clsbExtractedText.value = data.message || '';
                if (clsbExtractBadge) {
                    clsbExtractBadge.textContent = 'CRC16 Verified ✓';
                    clsbExtractBadge.className = 'badge badge-success';
                }

                // Extracted Secret Logo
                if (data.hasLogo && data.logoBase64) {
                    clsbExtractedLogoBase64 = data.logoBase64;
                    if (clsbExtractedLogoImg) clsbExtractedLogoImg.src = data.logoBase64;
                    if (clsbExtractedLogoContainer) clsbExtractedLogoContainer.style.display = 'block';
                } else {
                    clsbExtractedLogoBase64 = null;
                    if (clsbExtractedLogoContainer) clsbExtractedLogoContainer.style.display = 'none';
                }

                const logoSummary = data.hasLogo ? ' and secret logo' : '';
                showToast(`🔓 Secret extracted successfully${logoSummary}! (${data.payloadBytesExtracted} bytes)`, 'success');
            } catch (err) {
                console.error('Custom LSB Extract error:', err);
                showToast(`Extraction Failed: ${err.message}`, 'error');
                if (clsbExtractResultBox) clsbExtractResultBox.style.display = 'none';
            } finally {
                btnClsbExtract.disabled = false;
                btnClsbExtract.innerHTML = originalBtnText;
            }
        });

        // Download Carrier Image (Normalized pre-embed PNG for bit-exact manual comparison in Tab 3)
        btnClsbDownloadCarrier?.addEventListener('click', () => {
            if (!clsbCarrierDataUrl) return;
            const origBase = (clsbCarrierFile && clsbCarrierFile.name) ? clsbCarrierFile.name.replace(/\.[^/.]+$/, "") : 'carrier';
            triggerDownload(clsbCarrierDataUrl, `${origBase}_carrier.png`);
        });

        // Download Stego Image
        btnClsbDownload?.addEventListener('click', () => {
            if (!clsbStegoDataUrl) return;
            triggerDownload(clsbStegoDataUrl, 'stego_custom_lsb.png');
        });

        // Send Stego to Visual Comparator (Tab 3)
        btnClsbSendComparator?.addEventListener('click', () => {
            if (!clsbCarrierFile || !clsbStegoFile) {
                showToast('Please embed secret to create stego image first.', 'warning');
                return;
            }
            state.compareOrigFile = clsbCarrierFile;
            state.compareStegoFile = clsbStegoFile;
            state.lastClsbCarrierFile = clsbCarrierFile;
            state.lastClsbStegoFile = clsbStegoFile;

            const fnOrig = document.getElementById('compare-orig-filename');
            const fnStego = document.getElementById('compare-stego-filename');
            if (fnOrig) fnOrig.textContent = clsbCarrierFile.name;
            if (fnStego) fnStego.textContent = clsbStegoFile.name;

            refreshSplitImages();

            // Select custom-lsb radio in Tab 3
            const clsbRadio = document.querySelector('input[name="compare-roi-mode"][value="custom-lsb"]');
            if (clsbRadio) {
                clsbRadio.checked = true;
            }

            // Switch to Tab 3
            switchImageTab('tab-compare');

            showToast('📊 Transferring to Visual Comparator & Calculating Metrics...', 'info');

            setTimeout(() => {
                btnRunCompare?.click();
            }, 150);
        });

        // Copy Extracted Text
        btnClsbCopyExtracted?.addEventListener('click', async () => {
            const txt = clsbExtractedText?.value;
            if (!txt) return;
            try {
                await navigator.clipboard.writeText(txt);
                showToast('📋 Extracted message copied to clipboard!', 'success');
            } catch {
                clsbExtractedText.select();
                document.execCommand('copy');
                showToast('📋 Extracted message copied to clipboard!', 'success');
            }
        });

        // Tab switch re-draw for canvas dimension synchronization
        const tabClsbBtn = document.querySelector('.nav-tab[data-tab="tab-custom-lsb"]');
        tabClsbBtn?.addEventListener('click', () => {
            setTimeout(() => {
                if (lastIntelStats) {
                    drawHistogramLineChart(lastIntelStats.histR, lastIntelStats.histG, lastIntelStats.histB, lastIntelStats.histL);
                }
            }, 80);
        });

        // Initialize Image Intelligence to clean placeholder state
        computeAndRenderImageIntelligence();

        // Initial setup with Balanced preset
        applyPreset('balanced');
    }

    // =========================================================================
    // VTAB 0: Embed Secret (Video) - Full Steganography Studio Tab
    // =========================================================================
    function initVideoEmbedSecretTab() {
        const videoEmbedState = {
            videoFile: null,
            videoSessionId: null,
            originalVideoFile: null,
            originalVideoSessionId: null,
            originalDuration: 0,
            originalTotalFrames: 0,
            originalFps: 30,
            isTrimmed: false,
            trimStartSec: 0,
            trimEndSec: 0,
            videoDuration: 0,
            videoTotalFrames: 0,
            videoFps: 30,
            videoWidth: 0,
            videoHeight: 0,
            referenceFrameBlob: null,
            referenceFrameFile: null,
            referenceFrameImageObj: null,
            overlayImageObj: null,
            roi: { x: 0, y: 0, w: 0, h: 0 },
            isDrawingRoi: false,
            dragStart: { x: 0, y: 0 },
            logoFile: null,
            singleFrameCapacity: 0,
            totalVideoCapacity: 0,
            roiCoveragePercent: 100,
            minFrameIndex: 0,
            maxFrameCapacity: 0,
            maxFrameIndex: 0,
            validEmbeddedFrames: 0,
            skippedEmptyFrames: 0,
            usedIntervalScan: false,
            lastCapacitySignature: '',
            lastResultBlob: null,
            lastResultUrl: null,
            lastResultFilename: '',
            cannyStagesData: null,
            cannyFinalOverlayBase64: null,
            detectedAiCoveragePct: null,
            detectedCannyCoveragePct: null
        };

        // DOM References
        const dropzone = document.getElementById('video-embed-dropzone');
        const fileInput = document.getElementById('video-embed-file-input');
        const fileInfo = document.getElementById('video-embed-file-info');
        const filenameLabel = document.getElementById('video-embed-filename');
        const filesizeLabel = document.getElementById('video-embed-filesize');
        const metaBadge = document.getElementById('video-embed-meta-badge');

        const playerWrapper = document.getElementById('video-embed-player-wrapper');
        const previewPlayer = document.getElementById('video-embed-preview-player');
        const btnCaptureFrame = document.getElementById('btn-capture-video-frame');
        const frameTimestamp = document.getElementById('video-frame-timestamp');

        // Video Length Adjustment DOM References
        const trimPanel = document.getElementById('video-length-adjust-panel');
        const trimStatusBadge = document.getElementById('video-trim-status-badge');
        const trimStartInput = document.getElementById('video-trim-start-input');
        const trimEndInput = document.getElementById('video-trim-end-input');
        const trimStartRange = document.getElementById('video-trim-start-range');
        const trimEndRange = document.getElementById('video-trim-end-range');
        const trimSummaryText = document.getElementById('video-trim-summary-text');
        const btnApplyTrim = document.getElementById('btn-apply-video-trim');
        const btnResetTrim = document.getElementById('btn-reset-video-trim');
        const btnTrimSetStartNow = document.getElementById('btn-trim-set-start-player');
        const btnTrimSetEndNow = document.getElementById('btn-trim-set-end-player');
        const trimPresetBtns = document.querySelectorAll('.video-trim-preset-btn');

        const vCanvas = document.getElementById('video-embed-canvas');
        const vCtx = vCanvas?.getContext('2d');
        const vPlaceholder = document.getElementById('video-embed-placeholder');

        const messageInput = document.getElementById('video-embed-message');
        const charCount = document.getElementById('video-message-char-count');

        const btnSelectLogo = document.getElementById('btn-video-select-logo');
        const btnClearLogo = document.getElementById('btn-video-clear-logo');
        const logoInput = document.getElementById('video-embed-logo-input');
        const logoPreviewBox = document.getElementById('video-logo-preview-box');
        const logoThumb = document.getElementById('video-embed-logo-thumb');
        const logoName = document.getElementById('video-embed-logo-name');
        const logoStatus = document.getElementById('video-logo-file-status');

        const pwdInput = document.getElementById('video-embed-password');
        const btnTogglePwd = document.getElementById('btn-toggle-video-embed-pwd');
        const btnExecuteEmbed = document.getElementById('btn-execute-video-embed');

        // File drop & select handling
        dropzone?.addEventListener('click', () => fileInput?.click());
        dropzone?.addEventListener('dragover', (e) => {
            e.preventDefault();
            dropzone.classList.add('drag-over');
        });
        dropzone?.addEventListener('dragleave', () => dropzone.classList.remove('drag-over'));
        dropzone?.addEventListener('drop', (e) => {
            e.preventDefault();
            dropzone.classList.remove('drag-over');
            if (e.dataTransfer.files?.length) {
                handleVideoFile(e.dataTransfer.files[0]);
            }
        });
        fileInput?.addEventListener('change', (e) => {
            if (e.target.files?.length) {
                handleVideoFile(e.target.files[0]);
            }
        });

        function isVideoFile(file) {
            if (!file) return false;
            if (file.type && file.type.startsWith('video/')) return true;
            const ext = (file.name || '').toLowerCase();
            return ext.endsWith('.mp4') || ext.endsWith('.avi') || ext.endsWith('.mov') || ext.endsWith('.mkv') || ext.endsWith('.webm');
        }

        function setTrimPresetActive(activeBtn) {
            trimPresetBtns.forEach(b => b.classList.toggle('active', b === activeBtn));
        }

        function syncTrimInputs(startVal, endVal) {
            const maxDur = Math.max(0.1, Number(videoEmbedState.originalDuration) || 0.1);
            let s = Math.max(0, Math.min(Number(startVal) || 0, Math.max(0, maxDur - 0.1)));
            let e = Math.max(s + 0.1, Math.min(Number(endVal) || maxDur, maxDur));
            if (maxDur <= 0.1) { s = 0; e = maxDur; }

            const sFixed = s.toFixed(1);
            const eFixed = e.toFixed(1);
            if (trimStartInput) trimStartInput.value = sFixed;
            if (trimEndInput) trimEndInput.value = eFixed;
            if (trimStartRange) trimStartRange.value = sFixed;
            if (trimEndRange) trimEndRange.value = eFixed;

            const segDur = Math.max(0.1, e - s);
            const estFrames = Math.max(1, Math.round(segDur * (videoEmbedState.originalFps || 30)));
            if (trimSummaryText) {
                trimSummaryText.textContent = `Selected: ${sFixed}s → ${eFixed}s (${segDur.toFixed(1)}s · ~${estFrames} frames)`;
            }
            return { startSec: parseFloat(sFixed), endSec: parseFloat(eFixed) };
        }

        function initTrimPanelForOriginal(durationSec, totalFrames, fps) {
            const maxDur = Math.max(0.1, Number(durationSec) || (totalFrames > 0 && fps > 0 ? totalFrames / fps : 0.1));
            videoEmbedState.originalDuration = maxDur;
            videoEmbedState.originalTotalFrames = totalFrames || 0;
            videoEmbedState.originalFps = fps || 30;
            videoEmbedState.isTrimmed = false;
            videoEmbedState.trimStartSec = 0;
            videoEmbedState.trimEndSec = maxDur;

            if (trimStartInput) { trimStartInput.min = '0'; trimStartInput.max = maxDur.toFixed(1); }
            if (trimEndInput) { trimEndInput.min = '0.1'; trimEndInput.max = maxDur.toFixed(1); }
            if (trimStartRange) { trimStartRange.min = '0'; trimStartRange.max = maxDur.toFixed(1); }
            if (trimEndRange) { trimEndRange.min = '0.1'; trimEndRange.max = maxDur.toFixed(1); }

            trimPresetBtns.forEach(btn => {
                const len = btn.dataset.trimLen;
                if (len === 'full') {
                    btn.disabled = false;
                    setTrimPresetActive(btn);
                } else {
                    const sec = parseFloat(len);
                    btn.disabled = maxDur <= sec + 0.15;
                }
            });

            syncTrimInputs(0, maxDur);
            if (trimStatusBadge) {
                trimStatusBadge.className = 'badge badge-secondary';
                trimStatusBadge.textContent = `Full Original (${maxDur.toFixed(1)}s)`;
            }
            if (btnResetTrim) btnResetTrim.style.display = 'none';
            if (trimPanel) trimPanel.style.display = 'block';
        }

        async function loadReferenceFrameIntoCanvas(frameBase64) {
            if (!frameBase64) return;
            return new Promise((resolve) => {
                const img = new Image();
                img.onload = () => {
                    videoEmbedState.referenceFrameImageObj = img;
                    if (vCanvas) {
                        vCanvas.width = img.naturalWidth;
                        vCanvas.height = img.naturalHeight;
                        vCanvas.style.display = 'block';
                    }
                    if (vPlaceholder) vPlaceholder.style.display = 'none';

                    const activeMode = document.querySelector('input[name="video-embed-roi-mode"]:checked')?.value || 'full';
                    if (activeMode === 'full') {
                        videoEmbedState.roi = { x: 0, y: 0, w: img.naturalWidth, h: img.naturalHeight };
                        document.getElementById('video-roi-x').value = 0;
                        document.getElementById('video-roi-y').value = 0;
                        document.getElementById('video-roi-w').value = img.naturalWidth;
                        document.getElementById('video-roi-h').value = img.naturalHeight;
                    }
                    videoEmbedState.overlayImageObj = null;

                    const blob = dataUrlToBlob(frameBase64);
                    if (blob) {
                        videoEmbedState.referenceFrameBlob = blob;
                        videoEmbedState.referenceFrameFile = new File([blob], 'reference_frame.png', { type: 'image/png' });
                    }

                    redrawVideoCanvas();
                    updateVideoCapacityBudget(0);
                    resolve();
                };
                img.src = frameBase64;
            });
        }

        async function applyVideoTrim(startSec, endSec) {
            if (!videoEmbedState.originalVideoFile && !videoEmbedState.videoFile) return;
            const { startSec: s, endSec: e } = syncTrimInputs(startSec, endSec);
            if (s <= 0.05 && e >= (videoEmbedState.originalDuration - 0.05)) {
                await resetToFullOriginalVideo();
                return;
            }

            if (btnApplyTrim) {
                btnApplyTrim.disabled = true;
                btnApplyTrim.textContent = '⏳ Trimming...';
            }

            try {
                const fd = new FormData();
                if (videoEmbedState.originalVideoSessionId) {
                    fd.append('videoSessionId', videoEmbedState.originalVideoSessionId);
                } else if (videoEmbedState.originalVideoFile) {
                    fd.append('videoFile', videoEmbedState.originalVideoFile);
                }
                if (videoEmbedState.originalVideoFile?.name) {
                    fd.append('originalFileName', videoEmbedState.originalVideoFile.name);
                }
                fd.append('startSec', s);
                fd.append('endSec', e);

                const res = await fetch('/api/videoid/trim-video', { method: 'POST', body: fd });
                const rawText = await res.text();
                let data = null;
                if (rawText) {
                    try { data = JSON.parse(rawText); } catch { }
                }
                if (!data) {
                    throw new Error(`Server returned HTTP ${res.status} (${res.statusText || 'empty response'}). Make sure the latest backend is running.`);
                }
                if (!res.ok || !data.success) {
                    throw new Error(data.errorMessage || `Failed to trim video (HTTP ${res.status}).`);
                }

                const dlRes = await fetch(data.trimmedVideoUrl);
                if (!dlRes.ok) throw new Error('Failed to load trimmed video stream.');
                const trimmedBlob = await dlRes.blob();
                const trimmedName = data.fileName || 'carrier_trimmed.mp4';
                const trimmedMime = trimmedName.toLowerCase().endsWith('.avi') ? 'video/avi' : 'video/mp4';
                const trimmedFile = new File([trimmedBlob], trimmedName, { type: trimmedMime });

                videoEmbedState.videoFile = trimmedFile;
                videoEmbedState.videoSessionId = data.videoSessionId || null;
                videoEmbedState.videoDuration = data.durationSec || (e - s);
                videoEmbedState.videoTotalFrames = data.totalFrames || 0;
                videoEmbedState.videoFps = data.fps || videoEmbedState.originalFps;
                videoEmbedState.videoWidth = data.width || videoEmbedState.videoWidth;
                videoEmbedState.videoHeight = data.height || videoEmbedState.videoHeight;
                videoEmbedState.isTrimmed = true;
                videoEmbedState.trimStartSec = s;
                videoEmbedState.trimEndSec = e;
                videoEmbedState.lastCapacitySignature = '';

                if (filenameLabel) filenameLabel.textContent = trimmedName;
                if (filesizeLabel) filesizeLabel.textContent = formatBytes(trimmedFile.size);
                if (metaBadge) {
                    metaBadge.textContent = `${data.width}×${data.height} • ${Math.round(data.fps)}fps • ${data.totalFrames} frames (${data.durationSec}s)`;
                    metaBadge.style.display = 'inline-block';
                }
                if (trimStatusBadge) {
                    trimStatusBadge.className = 'badge badge-accent';
                    trimStatusBadge.textContent = `✂️ ${s.toFixed(1)}s → ${e.toFixed(1)}s (${data.durationSec}s)`;
                }
                if (btnResetTrim) btnResetTrim.style.display = 'inline-flex';

                if (previewPlayer) {
                    previewPlayer.src = data.webPreviewUrl || URL.createObjectURL(trimmedFile);
                    previewPlayer.load();
                }

                if (data.frameBase64) {
                    await loadReferenceFrameIntoCanvas(data.frameBase64);
                } else {
                    updateVideoCapacityBudget(0);
                }

                showToast(`Video length adjusted to ${data.durationSec}s (${data.totalFrames} frames).`, 'success');
            } catch (err) {
                showToast(`Trim error: ${err.message}`, 'error');
            } finally {
                if (btnApplyTrim) {
                    btnApplyTrim.disabled = false;
                    btnApplyTrim.textContent = '✂️ Apply Video Length';
                }
            }
        }

        async function resetToFullOriginalVideo() {
            const origFile = videoEmbedState.originalVideoFile;
            if (!origFile) return;

            videoEmbedState.videoFile = origFile;
            videoEmbedState.videoSessionId = videoEmbedState.originalVideoSessionId;
            videoEmbedState.videoDuration = videoEmbedState.originalDuration;
            videoEmbedState.videoTotalFrames = videoEmbedState.originalTotalFrames;
            videoEmbedState.videoFps = videoEmbedState.originalFps;
            videoEmbedState.isTrimmed = false;
            videoEmbedState.trimStartSec = 0;
            videoEmbedState.trimEndSec = videoEmbedState.originalDuration;
            videoEmbedState.lastCapacitySignature = '';

            syncTrimInputs(0, videoEmbedState.originalDuration);
            setTrimPresetActive(document.querySelector('.video-trim-preset-btn[data-trim-len="full"]'));

            if (filenameLabel) filenameLabel.textContent = origFile.name;
            if (filesizeLabel) filesizeLabel.textContent = formatBytes(origFile.size);
            if (metaBadge) {
                metaBadge.textContent = `${videoEmbedState.videoWidth}×${videoEmbedState.videoHeight} • ${Math.round(videoEmbedState.originalFps)}fps • ${videoEmbedState.originalTotalFrames} frames`;
            }
            if (trimStatusBadge) {
                trimStatusBadge.className = 'badge badge-secondary';
                trimStatusBadge.textContent = `Full Original (${videoEmbedState.originalDuration.toFixed(1)}s)`;
            }
            if (btnResetTrim) btnResetTrim.style.display = 'none';

            if (previewPlayer) {
                const isAvi = (origFile.name || '').toLowerCase().endsWith('.avi');
                if (!isAvi) {
                    previewPlayer.src = URL.createObjectURL(origFile);
                    previewPlayer.load();
                } else {
                    const pFd = new FormData();
                    pFd.append('videoFile', origFile);
                    fetch('/api/videoid/generate-web-preview', { method: 'POST', body: pFd })
                        .then(r => r.json())
                        .then(p => { if (p.success && p.webPreviewUrl) { previewPlayer.src = p.webPreviewUrl; previewPlayer.load(); } })
                        .catch(() => {});
                }
            }

            try {
                const fd = new FormData();
                if (videoEmbedState.originalVideoSessionId) {
                    fd.append('videoSessionId', videoEmbedState.originalVideoSessionId);
                } else {
                    fd.append('videoFile', origFile);
                }
                fd.append('atTimestampSec', 0);
                const res = await fetch('/api/videoid/extract-reference-frame', { method: 'POST', body: fd });
                const data = await res.json();
                if (data.success && data.frameBase64) {
                    await loadReferenceFrameIntoCanvas(data.frameBase64);
                } else {
                    updateVideoCapacityBudget(0);
                }
            } catch {
                updateVideoCapacityBudget(0);
            }
            showToast('Restored full original carrier video.', 'info');
        }

        trimStartInput?.addEventListener('input', () => {
            setTrimPresetActive(null);
            syncTrimInputs(trimStartInput.value, trimEndInput?.value);
        });
        trimEndInput?.addEventListener('input', () => {
            setTrimPresetActive(null);
            syncTrimInputs(trimStartInput?.value, trimEndInput.value);
        });
        trimStartRange?.addEventListener('input', () => {
            setTrimPresetActive(null);
            syncTrimInputs(trimStartRange.value, trimEndRange?.value);
        });
        trimEndRange?.addEventListener('input', () => {
            setTrimPresetActive(null);
            syncTrimInputs(trimStartRange?.value, trimEndRange.value);
        });
        btnTrimSetStartNow?.addEventListener('click', () => {
            if (!previewPlayer) return;
            setTrimPresetActive(null);
            const cur = videoEmbedState.isTrimmed ? (videoEmbedState.trimStartSec + (previewPlayer.currentTime || 0)) : (previewPlayer.currentTime || 0);
            syncTrimInputs(cur, trimEndInput?.value);
        });
        btnTrimSetEndNow?.addEventListener('click', () => {
            if (!previewPlayer) return;
            setTrimPresetActive(null);
            const cur = videoEmbedState.isTrimmed ? (videoEmbedState.trimStartSec + (previewPlayer.currentTime || 0)) : (previewPlayer.currentTime || 0);
            syncTrimInputs(trimStartInput?.value, cur);
        });
        trimPresetBtns.forEach(btn => {
            btn.addEventListener('click', async () => {
                setTrimPresetActive(btn);
                const len = btn.dataset.trimLen;
                if (len === 'full') {
                    await resetToFullOriginalVideo();
                } else {
                    const sec = parseFloat(len);
                    await applyVideoTrim(0, Math.min(sec, videoEmbedState.originalDuration || sec));
                }
            });
        });
        btnApplyTrim?.addEventListener('click', async () => {
            await applyVideoTrim(trimStartInput?.value || 0, trimEndInput?.value || videoEmbedState.originalDuration);
        });
        btnResetTrim?.addEventListener('click', async () => {
            await resetToFullOriginalVideo();
        });

        async function handleVideoFile(file) {
            if (!isVideoFile(file)) {
                showToast('Please select a valid video file (MP4, AVI, MOV, WebM).', 'error');
                return;
            }

            videoEmbedState.videoFile = file;
            videoEmbedState.videoSessionId = null;
            videoEmbedState.originalVideoFile = file;
            videoEmbedState.originalVideoSessionId = null;
            videoEmbedState.isTrimmed = false;
            if (trimPanel) trimPanel.style.display = 'none';
            videoEmbedState.lastCapacitySignature = '';
            videoEmbedState.singleFrameCapacity = 0;
            videoEmbedState.totalVideoCapacity = 0;
            videoEmbedState.usedIntervalScan = false;
            videoEmbedState.detectedAiCoveragePct = null;
            videoEmbedState.detectedCannyCoveragePct = null;
            if (filenameLabel) filenameLabel.textContent = file.name;
            if (filesizeLabel) filesizeLabel.textContent = formatBytes(file.size);
            if (fileInfo) fileInfo.style.display = 'flex';

            const isAvi = (file.name || '').toLowerCase().endsWith('.avi');
            if (previewPlayer) {
                if (!isAvi) {
                    previewPlayer.src = URL.createObjectURL(file);
                    previewPlayer.load();
                }
                if (playerWrapper) playerWrapper.style.display = 'block';
            }

            if (isAvi) {
                // Background transcode request for AVI without blocking reference frame extraction
                const pFd = new FormData();
                pFd.append('videoFile', file);
                fetch('/api/videoid/generate-web-preview', { method: 'POST', body: pFd })
                    .then(res => res.json())
                    .then(pData => {
                        if (pData.success && pData.webPreviewUrl && previewPlayer) {
                            previewPlayer.src = pData.webPreviewUrl;
                            previewPlayer.load();
                        }
                    })
                    .catch(e => console.warn('Background AVI preview transcode notice:', e));
            }

            showToast(`Decoding carrier video '${file.name}' with OpenCV...`, 'info');

            try {
                const fd = new FormData();
                fd.append('videoFile', file);
                fd.append('video', file);
                fd.append('atTimestampSec', 0);
                fd.append('timestampSec', 0);

                const res = await fetch('/api/videoid/extract-reference-frame', {
                    method: 'POST',
                    body: fd
                });
                const data = await res.json();
                if (!res.ok || !data.success) {
                    throw new Error(data.errorMessage || 'Failed to extract reference frame.');
                }

                const frameBase64 = data.frameBase64 || data.base64Png;
                if (!frameBase64) {
                    throw new Error('No frame data returned from video decoder.');
                }

                if (data.webPreviewUrl && previewPlayer) {
                    previewPlayer.src = data.webPreviewUrl;
                    previewPlayer.load();
                }

                videoEmbedState.videoSessionId = data.videoSessionId || null;
                videoEmbedState.originalVideoFile = file;
                videoEmbedState.originalVideoSessionId = data.videoSessionId || null;
                videoEmbedState.videoFps = data.fps || 30;
                videoEmbedState.videoTotalFrames = data.totalFrames || 0;
                videoEmbedState.videoDuration = data.durationSec || 0;
                videoEmbedState.videoWidth = data.width;
                videoEmbedState.videoHeight = data.height;
                initTrimPanelForOriginal(data.durationSec || 0, data.totalFrames || 0, data.fps || 30);

                if (metaBadge) {
                    metaBadge.textContent = `${data.width}×${data.height} • ${Math.round(data.fps)}fps • ${data.totalFrames} frames`;
                    metaBadge.style.display = 'inline-block';
                }

                await loadReferenceFrameIntoCanvas(frameBase64);
                showToast('Reference frame extracted! Ready for ROI & steganography.', 'success');
            } catch (err) {
                showToast(`Video analysis error: ${err.message}`, 'error');
            }
        }

        // Capture timestamped frame
        btnCaptureFrame?.addEventListener('click', async () => {
            if (!videoEmbedState.videoFile || !previewPlayer) return;
            const curTime = previewPlayer.currentTime || 0;
            btnCaptureFrame.disabled = true;
            btnCaptureFrame.textContent = '⏳ Capturing Frame...';

            try {
                const fd = new FormData();
                if (videoEmbedState.videoSessionId) {
                    fd.append('videoSessionId', videoEmbedState.videoSessionId);
                } else {
                    fd.append('videoFile', videoEmbedState.videoFile);
                    fd.append('video', videoEmbedState.videoFile);
                }
                fd.append('atTimestampSec', curTime);
                fd.append('timestampSec', curTime);

                const res = await fetch('/api/videoid/extract-reference-frame', { method: 'POST', body: fd });
                const data = await res.json();
                const frameBase64 = data.frameBase64 || data.base64Png;
                if (data.success && frameBase64) {
                    const frameNum = Math.round(curTime * videoEmbedState.videoFps);
                    if (frameTimestamp) frameTimestamp.textContent = `Frame ~${frameNum} (${curTime.toFixed(2)}s)`;

                    const img = new Image();
                    img.onload = () => {
                        videoEmbedState.referenceFrameImageObj = img;
                        if (vCanvas) {
                            vCanvas.width = img.naturalWidth;
                            vCanvas.height = img.naturalHeight;
                        }
                        const blob = dataUrlToBlob(frameBase64);
                        if (blob) {
                            videoEmbedState.referenceFrameBlob = blob;
                            videoEmbedState.referenceFrameFile = new File([blob], 'reference_frame.png', { type: 'image/png' });
                        }
                        videoEmbedState.overlayImageObj = null;
                        redrawVideoCanvas();
                        updateVideoCapacityBudget();
                        showToast(`Captured reference frame at ${curTime.toFixed(2)}s!`, 'success');
                    };
                    img.src = frameBase64;
                }
            } catch (e) {
                showToast('Failed to capture frame: ' + e.message, 'error');
            } finally {
                btnCaptureFrame.disabled = false;
                btnCaptureFrame.textContent = '📸 Capture Current Frame for ROI';
            }
        });

        // Canvas Drawing and Mouse Drag ROI
        function redrawVideoCanvas() {
            if (!videoEmbedState.referenceFrameImageObj || !vCtx || !vCanvas) return;
            vCtx.clearRect(0, 0, vCanvas.width, vCanvas.height);
            vCtx.drawImage(videoEmbedState.referenceFrameImageObj, 0, 0);

            if (videoEmbedState.overlayImageObj) {
                vCtx.drawImage(videoEmbedState.overlayImageObj, 0, 0);
            }

            const activeMode = document.querySelector('input[name="video-embed-roi-mode"]:checked')?.value || 'full';
            if (activeMode === 'manual' && videoEmbedState.roi.w > 0 && videoEmbedState.roi.h > 0) {
                vCtx.strokeStyle = '#00ffe6';
                vCtx.lineWidth = 3;
                vCtx.strokeRect(videoEmbedState.roi.x, videoEmbedState.roi.y, videoEmbedState.roi.w, videoEmbedState.roi.h);
                vCtx.fillStyle = 'rgba(0, 255, 230, 0.2)';
                vCtx.fillRect(videoEmbedState.roi.x, videoEmbedState.roi.y, videoEmbedState.roi.w, videoEmbedState.roi.h);
            }
        }

        vCanvas?.addEventListener('mousedown', (e) => {
            const activeMode = document.querySelector('input[name="video-embed-roi-mode"]:checked')?.value;
            if (activeMode !== 'manual') return;

            const rect = vCanvas.getBoundingClientRect();
            const scaleX = vCanvas.width / rect.width;
            const scaleY = vCanvas.height / rect.height;

            videoEmbedState.isDrawingRoi = true;
            videoEmbedState.dragStart = {
                x: Math.round((e.clientX - rect.left) * scaleX),
                y: Math.round((e.clientY - rect.top) * scaleY)
            };
            videoEmbedState.overlayImageObj = null;
        });

        vCanvas?.addEventListener('mousemove', (e) => {
            if (!videoEmbedState.isDrawingRoi || !vCanvas) return;
            const rect = vCanvas.getBoundingClientRect();
            const scaleX = vCanvas.width / rect.width;
            const scaleY = vCanvas.height / rect.height;

            const curX = Math.round((e.clientX - rect.left) * scaleX);
            const curY = Math.round((e.clientY - rect.top) * scaleY);

            const x = Math.min(videoEmbedState.dragStart.x, curX);
            const y = Math.min(videoEmbedState.dragStart.y, curY);
            const w = Math.abs(curX - videoEmbedState.dragStart.x);
            const h = Math.abs(curY - videoEmbedState.dragStart.y);

            videoEmbedState.roi = { x, y, w, h };
            document.getElementById('video-roi-x').value = x;
            document.getElementById('video-roi-y').value = y;
            document.getElementById('video-roi-w').value = w;
            document.getElementById('video-roi-h').value = h;

            redrawVideoCanvas();
            renderVideoBudgetInstantPreview();
        });

        vCanvas?.addEventListener('mouseup', () => {
            if (videoEmbedState.isDrawingRoi) {
                videoEmbedState.isDrawingRoi = false;
                updateVideoCapacityBudget(100);
            }
        });

        // ROI inputs
        ['video-roi-x', 'video-roi-y', 'video-roi-w', 'video-roi-h'].forEach(id => {
            const inp = document.getElementById(id);
            inp?.addEventListener('input', () => {
                videoEmbedState.roi = {
                    x: parseInt(document.getElementById('video-roi-x').value, 10) || 0,
                    y: parseInt(document.getElementById('video-roi-y').value, 10) || 0,
                    w: parseInt(document.getElementById('video-roi-w').value, 10) || 0,
                    h: parseInt(document.getElementById('video-roi-h').value, 10) || 0
                };
                redrawVideoCanvas();
                updateVideoCapacityBudget();
            });
        });

        // ROI Mode Selector
        document.querySelectorAll('input[name="video-embed-roi-mode"]').forEach(r => {
            r.addEventListener('change', () => {
                const mode = r.value;
                document.getElementById('video-manual-roi-controls').style.display = mode === 'manual' ? 'block' : 'none';
                document.getElementById('video-ai-roi-controls').style.display = mode === 'ai' ? 'block' : 'none';
                document.getElementById('video-canny-roi-controls').style.display = mode === 'grayscale' ? 'block' : 'none';
                const cannyStages = document.getElementById('video-canny-stages-section');
                if (cannyStages) cannyStages.style.display = mode === 'grayscale' ? 'block' : 'none';

                if (mode === 'full') {
                    if (vCanvas) {
                        videoEmbedState.roi = { x: 0, y: 0, w: vCanvas.width, h: vCanvas.height };
                    }
                    videoEmbedState.overlayImageObj = null;
                    redrawVideoCanvas();
                    updateVideoCapacityBudget(0);
                } else if (mode === 'manual') {
                    videoEmbedState.overlayImageObj = null;
                    if (vCanvas && (!videoEmbedState.roi.w || !videoEmbedState.roi.h ||
                        (videoEmbedState.roi.w === vCanvas.width && videoEmbedState.roi.h === vCanvas.height))) {
                        const dw = Math.max(20, Math.round(vCanvas.width * 0.5));
                        const dh = Math.max(20, Math.round(vCanvas.height * 0.5));
                        const dx = Math.round((vCanvas.width - dw) / 2);
                        const dy = Math.round((vCanvas.height - dh) / 2);
                        videoEmbedState.roi = { x: dx, y: dy, w: dw, h: dh };
                        const rx = document.getElementById('video-roi-x'); if (rx) rx.value = dx;
                        const ry = document.getElementById('video-roi-y'); if (ry) ry.value = dy;
                        const rw = document.getElementById('video-roi-w'); if (rw) rw.value = dw;
                        const rh = document.getElementById('video-roi-h'); if (rh) rh.value = dh;
                    }
                    redrawVideoCanvas();
                    updateVideoCapacityBudget(0);
                } else if (mode === 'ai') {
                    renderVideoBudgetInstantPreview();
                    document.getElementById('btn-run-video-ai-roi')?.click();
                } else if (mode === 'grayscale') {
                    renderVideoBudgetInstantPreview();
                    document.getElementById('btn-run-video-canny-roi')?.click();
                }
            });
        });

        // AI ROI Execution
        const btnRunVideoAi = document.getElementById('btn-run-video-ai-roi');
        const videoAiStatus = document.getElementById('video-ai-roi-status');
        btnRunVideoAi?.addEventListener('click', async () => {
            if (!videoEmbedState.referenceFrameFile) {
                showToast('Please upload a carrier video first!', 'error');
                return;
            }
            btnRunVideoAi.disabled = true;
            if (videoAiStatus) videoAiStatus.textContent = 'Running AI Segmentation (YOLOv8)...';

            try {
                const fd = new FormData();
                fd.append('file', videoEmbedState.referenceFrameFile);
                const res = await fetch('/api/stego/detect-roi', { method: 'POST', body: fd });
                const data = await res.json();
                if (data.success && (data.previewOverlayBase64 || data.maskBase64)) {
                    if (typeof data.roiCoveragePercent === 'number') {
                        videoEmbedState.detectedAiCoveragePct = data.roiCoveragePercent;
                    }
                    if (data.roiWidth > 0 && data.roiHeight > 0) {
                        videoEmbedState.roi = { x: data.roiX, y: data.roiY, w: data.roiWidth, h: data.roiHeight };
                        const rx = document.getElementById('video-roi-x'); if (rx) rx.value = data.roiX;
                        const ry = document.getElementById('video-roi-y'); if (ry) ry.value = data.roiY;
                        const rw = document.getElementById('video-roi-w'); if (rw) rw.value = data.roiWidth;
                        const rh = document.getElementById('video-roi-h'); if (rh) rh.value = data.roiHeight;
                    }
                    const overlaySrc = data.previewOverlayBase64 || data.maskBase64;
                    const overlayImg = new Image();
                    overlayImg.onload = () => {
                        videoEmbedState.overlayImageObj = overlayImg;
                        redrawVideoCanvas();
                        updateVideoCapacityBudget(0);
                        if (videoAiStatus) videoAiStatus.textContent = `Detected (${data.roiCoveragePercent || 35}%)`;
                        showToast(`AI Silhouette Detected! (${data.roiCoveragePercent || 35}% coverage)`, 'success');
                    };
                    overlayImg.src = overlaySrc;
                } else {
                    videoEmbedState.detectedAiCoveragePct = 0;
                    videoEmbedState.overlayImageObj = null;
                    redrawVideoCanvas();
                    updateVideoCapacityBudget(0);
                    if (videoAiStatus) videoAiStatus.textContent = data.errorMessage || 'No Human Silhouette Detected';
                    showToast(data.errorMessage || 'No human or object detected in reference frame.', 'info');
                }
            } catch (err) {
                if (videoAiStatus) videoAiStatus.textContent = 'AI Detection Error';
                updateVideoCapacityBudget(0);
                showToast('AI Detection Error: ' + err.message, 'error');
            } finally {
                btnRunVideoAi.disabled = false;
            }
        });

        // Canny ROI Execution & 4-Stage Breakdown
        const btnRunVideoCanny = document.getElementById('btn-run-video-canny-roi');
        const videoCannyStatus = document.getElementById('video-canny-roi-status');

        function renderVideoCannyPipelineStages(data) {
            const cannyStagesSection = document.getElementById('video-canny-stages-section');
            if (cannyStagesSection) cannyStagesSection.style.display = 'block';

            if (!data.stages || !data.stages.length) return;

            videoEmbedState.cannyStagesData = data.stages;
            videoEmbedState.cannyFinalOverlayBase64 = data.previewOverlayBase64;

            data.stages.forEach(s => {
                const imgElem = document.getElementById(`video-canny-stage-img-${s.step}`);
                const loadingElem = document.getElementById(`video-canny-stage-loading-${s.step}`);
                if (imgElem && s.imageBase64) {
                    imgElem.src = s.imageBase64;
                    imgElem.style.display = 'block';
                    if (loadingElem) loadingElem.style.display = 'none';
                }
            });
        }

        btnRunVideoCanny?.addEventListener('click', async () => {
            if (!videoEmbedState.referenceFrameFile) {
                showToast('Please upload a carrier video first!', 'error');
                return;
            }
            btnRunVideoCanny.disabled = true;
            if (videoCannyStatus) videoCannyStatus.textContent = 'Running OpenCV Canny...';

            try {
                const fd = new FormData();
                fd.append('file', videoEmbedState.referenceFrameFile);
                const res = await fetch('/api/stego/detect-canny-roi', { method: 'POST', body: fd });
                const data = await res.json();
                if (data.success) {
                    if (typeof data.roiCoveragePercent === 'number') {
                        videoEmbedState.detectedCannyCoveragePct = data.roiCoveragePercent;
                    }
                    renderVideoCannyPipelineStages(data);
                    if (data.previewOverlayBase64) {
                        const overlayImg = new Image();
                        overlayImg.onload = () => {
                            videoEmbedState.overlayImageObj = overlayImg;
                            redrawVideoCanvas();
                            updateVideoCapacityBudget(0);
                            if (videoCannyStatus) videoCannyStatus.textContent = `Edges Extracted (${data.roiCoveragePercent || 15}%)`;
                        };
                        overlayImg.src = data.previewOverlayBase64;
                    } else {
                        updateVideoCapacityBudget(0);
                    }
                } else {
                    updateVideoCapacityBudget(0);
                }
            } catch {
                if (videoCannyStatus) videoCannyStatus.textContent = 'Canny Error';
                updateVideoCapacityBudget(0);
            } finally {
                btnRunVideoCanny.disabled = false;
            }
        });

        // Click on Canny Stage cards
        document.querySelectorAll('#video-canny-stages-grid .canny-stage-card').forEach(card => {
            card.addEventListener('click', () => {
                const step = parseInt(card.dataset.videoStage, 10);
                if (!videoEmbedState.cannyStagesData) return;
                const stageObj = videoEmbedState.cannyStagesData.find(s => s.step === step);
                if (stageObj && stageObj.imageBase64) {
                    const tempImg = new Image();
                    tempImg.onload = () => {
                        videoEmbedState.overlayImageObj = tempImg;
                        redrawVideoCanvas();
                    };
                    tempImg.src = stageObj.imageBase64;
                }
            });
        });

        document.getElementById('btn-show-video-canny-final-roi')?.addEventListener('click', () => {
            if (videoEmbedState.cannyFinalOverlayBase64) {
                const tempImg = new Image();
                tempImg.onload = () => {
                    videoEmbedState.overlayImageObj = tempImg;
                    redrawVideoCanvas();
                };
                tempImg.src = videoEmbedState.cannyFinalOverlayBase64;
            }
        });

        // Frame Interval Selection & Custom Input Logic
        function getSelectedFrameInterval() {
            const checked = document.querySelector('input[name="video-frame-interval"]:checked');
            if (!checked) return 1;
            if (checked.value === 'custom') {
                const customInput = document.getElementById('video-custom-interval-input');
                const customVal = parseInt(customInput?.value || '10', 10);
                return isNaN(customVal) || customVal < 1 ? 1 : customVal;
            }
            const parsed = parseInt(checked.value, 10);
            return isNaN(parsed) || parsed < 1 ? 1 : parsed;
        }

        function updateFrameIntervalUI(debounceOverrideMs = null) {
            const interval = getSelectedFrameInterval();
            const badge = document.getElementById('video-frame-interval-badge');
            if (badge) {
                if (interval === 1) {
                    badge.textContent = 'Every Frame (Continuous, Incl. Frame 0)';
                } else {
                    const sec = (interval / (videoEmbedState.videoFps || 30)).toFixed(2);
                    badge.textContent = `Every ${interval} Frames (~${sec}s, Incl. Frame 0)`;
                }
            }
            document.querySelectorAll('input[name="video-frame-interval"]').forEach(r => {
                const pill = r.closest('.radio-pill');
                if (pill) {
                    pill.classList.toggle('active', r.checked);
                }
            });
            updateVideoCapacityBudget(debounceOverrideMs);
        }

        document.querySelectorAll('input[name="video-frame-interval"]').forEach(radio => {
            radio.addEventListener('change', () => updateFrameIntervalUI(80));
        });

        const customIntervalInput = document.getElementById('video-custom-interval-input');
        customIntervalInput?.addEventListener('input', () => {
            const radioCustom = document.getElementById('radio-interval-custom');
            if (radioCustom) radioCustom.checked = true;
            updateFrameIntervalUI(450);
        });
        customIntervalInput?.addEventListener('change', () => {
            const radioCustom = document.getElementById('radio-interval-custom');
            if (radioCustom) radioCustom.checked = true;
            updateFrameIntervalUI(80);
        });
        customIntervalInput?.addEventListener('keydown', (e) => {
            if (e.key === 'Enter') {
                e.preventDefault();
                const radioCustom = document.getElementById('radio-interval-custom');
                if (radioCustom) radioCustom.checked = true;
                updateFrameIntervalUI(0);
            }
        });
        customIntervalInput?.addEventListener('focus', () => {
            const radioCustom = document.getElementById('radio-interval-custom');
            if (radioCustom && !radioCustom.checked) {
                radioCustom.checked = true;
                updateFrameIntervalUI(80);
            }
        });

        // KARLS Matrix Checkbox & Preset Logic
        function getVideoKarlsConfig() {
            const bitsR = [];
            const bitsG = [];
            const bitsB = [];
            if (document.getElementById('video-karls-master-r')?.checked) {
                if (document.getElementById('video-karls-r-0')?.checked) bitsR.push(0);
                if (document.getElementById('video-karls-r-1')?.checked) bitsR.push(1);
                if (document.getElementById('video-karls-r-2')?.checked) bitsR.push(2);
            }
            if (document.getElementById('video-karls-master-g')?.checked) {
                if (document.getElementById('video-karls-g-0')?.checked) bitsG.push(0);
                if (document.getElementById('video-karls-g-1')?.checked) bitsG.push(1);
                if (document.getElementById('video-karls-g-2')?.checked) bitsG.push(2);
            }
            if (document.getElementById('video-karls-master-b')?.checked) {
                if (document.getElementById('video-karls-b-0')?.checked) bitsB.push(0);
                if (document.getElementById('video-karls-b-1')?.checked) bitsB.push(1);
                if (document.getElementById('video-karls-b-2')?.checked) bitsB.push(2);
            }
            return {
                BitsR: bitsR,
                BitsG: bitsG,
                BitsB: bitsB
            };
        }

        function syncVideoKarlsMatrixUI() {
            const cfg = getVideoKarlsConfig();
            const rDepth = cfg.BitsR.length;
            const gDepth = cfg.BitsG.length;
            const bDepth = cfg.BitsB.length;
            const totalBpp = rDepth + gDepth + bDepth;

            const depthR = document.getElementById('video-karls-depth-r');
            const depthG = document.getElementById('video-karls-depth-g');
            const depthB = document.getElementById('video-karls-depth-b');
            const totalBadge = document.getElementById('video-karls-matrix-bpp-badge');
            const activePlanes = document.getElementById('video-karls-active-planes-text');

            if (depthR) depthR.textContent = `${rDepth} bpp`;
            if (depthG) depthG.textContent = `${gDepth} bpp`;
            if (depthB) depthB.textContent = `${bDepth} bpp`;
            if (totalBadge) totalBadge.textContent = `${totalBpp} bpp (Max)`;
            if (activePlanes) activePlanes.textContent = `R:${rDepth}b G:${gDepth}b B:${bDepth}b (${totalBpp} bpp max)`;
        }

        function applyVideoKarlsPreset(presetName) {
            document.querySelectorAll('.video-karls-preset-btn').forEach(btn => {
                btn.classList.toggle('active', btn.dataset.preset === presetName);
            });

            const masterR = document.getElementById('video-karls-master-r');
            const masterG = document.getElementById('video-karls-master-g');
            const masterB = document.getElementById('video-karls-master-b');

            const r0 = document.getElementById('video-karls-r-0');
            const r1 = document.getElementById('video-karls-r-1');
            const r2 = document.getElementById('video-karls-r-2');

            const g0 = document.getElementById('video-karls-g-0');
            const g1 = document.getElementById('video-karls-g-1');
            const g2 = document.getElementById('video-karls-g-2');

            const b0 = document.getElementById('video-karls-b-0');
            const b1 = document.getElementById('video-karls-b-1');
            const b2 = document.getElementById('video-karls-b-2');

            if (presetName === 'full') {
                if (masterR) masterR.checked = true; if (r0) r0.checked = true; if (r1) r1.checked = true; if (r2) r2.checked = true;
                if (masterG) masterG.checked = true; if (g0) g0.checked = true; if (g1) g1.checked = true; if (g2) g2.checked = true;
                if (masterB) masterB.checked = true; if (b0) b0.checked = true; if (b1) b1.checked = true; if (b2) b2.checked = true;
            } else if (presetName === 'green-immune') {
                if (masterR) masterR.checked = true; if (r0) r0.checked = true; if (r1) r1.checked = true; if (r2) r2.checked = true;
                if (masterG) masterG.checked = false; if (g0) g0.checked = false; if (g1) g1.checked = false; if (g2) g2.checked = false;
                if (masterB) masterB.checked = true; if (b0) b0.checked = true; if (b1) b1.checked = true; if (b2) b2.checked = true;
            } else if (presetName === 'stealth') {
                if (masterR) masterR.checked = true; if (r0) r0.checked = true; if (r1) r1.checked = false; if (r2) r2.checked = false;
                if (masterG) masterG.checked = true; if (g0) g0.checked = true; if (g1) g1.checked = false; if (g2) g2.checked = false;
                if (masterB) masterB.checked = true; if (b0) b0.checked = true; if (b1) b1.checked = false; if (b2) b2.checked = false;
            } else if (presetName === 'blue') {
                if (masterR) masterR.checked = false; if (r0) r0.checked = false; if (r1) r1.checked = false; if (r2) r2.checked = false;
                if (masterG) masterG.checked = false; if (g0) g0.checked = false; if (g1) g1.checked = false; if (g2) g2.checked = false;
                if (masterB) masterB.checked = true; if (b0) b0.checked = true; if (b1) b1.checked = true; if (b2) b2.checked = true;
            }

            syncVideoKarlsMatrixUI();
            updateVideoCapacityBudget();
        }

        document.querySelectorAll('.video-karls-preset-btn').forEach(btn => {
            btn.addEventListener('click', () => applyVideoKarlsPreset(btn.dataset.preset));
        });

        // Wire master checkboxes
        ['r', 'g', 'b'].forEach(ch => {
            const master = document.getElementById(`video-karls-master-${ch}`);
            master?.addEventListener('change', () => {
                [0, 1, 2].forEach(bit => {
                    const bitChk = document.getElementById(`video-karls-${ch}-${bit}`);
                    if (bitChk) bitChk.checked = master.checked;
                });
                syncVideoKarlsMatrixUI();
                updateVideoCapacityBudget();
            });
        });

        // Wire bit checkboxes
        document.querySelectorAll('.video-karls-bit-chk').forEach(chk => {
            chk.addEventListener('change', () => {
                const ch = chk.dataset.ch?.toLowerCase();
                const anyChecked = [0, 1, 2].some(b => document.getElementById(`video-karls-${ch}-${b}`)?.checked);
                const master = document.getElementById(`video-karls-master-${ch}`);
                if (master) master.checked = anyChecked;
                syncVideoKarlsMatrixUI();
                updateVideoCapacityBudget();
            });
        });

        // Message input
        messageInput?.addEventListener('input', () => {
            if (charCount) charCount.textContent = messageInput.value.length;
            updateVideoCapacityBudget();
        });

        // Logo Upload
        btnSelectLogo?.addEventListener('click', () => logoInput?.click());
        logoInput?.addEventListener('change', (e) => {
            const file = e.target.files[0];
            if (!file) return;
            videoEmbedState.logoFile = file;
            if (logoStatus) logoStatus.textContent = `${formatBytes(file.size)}`;
            if (logoName) logoName.textContent = file.name;
            const reader = new FileReader();
            reader.onload = (re) => {
                if (logoThumb) logoThumb.src = re.target.result;
                if (logoPreviewBox) logoPreviewBox.style.display = 'flex';
                if (btnClearLogo) btnClearLogo.style.display = 'inline-block';
                updateVideoCapacityBudget();
            };
            reader.readAsDataURL(file);
        });

        btnClearLogo?.addEventListener('click', () => {
            videoEmbedState.logoFile = null;
            if (logoInput) logoInput.value = '';
            if (logoPreviewBox) logoPreviewBox.style.display = 'none';
            if (btnClearLogo) btnClearLogo.style.display = 'none';
            if (logoStatus) logoStatus.textContent = 'No logo';
            updateVideoCapacityBudget();
        });

        // Password visibility toggle
        btnTogglePwd?.addEventListener('click', () => {
            if (pwdInput) {
                if (pwdInput.type === 'password') {
                    pwdInput.type = 'text';
                    btnTogglePwd.textContent = '🔒';
                } else {
                    pwdInput.type = 'password';
                    btnTogglePwd.textContent = '👁️';
                }
            }
        });

        // Budget Calculation & Update
        let videoCapDebounceTimer = null;
        let videoCapRequestSeq = 0;
        let videoCapAbortController = null;

        function computeVideoBudgetEstimate() {
            const text = messageInput?.value || '';
            const textBytes = text ? new TextEncoder().encode(text).length : 0;
            const logoBytes = videoEmbedState.logoFile ? videoEmbedState.logoFile.size : 0;
            const hasPayload = textBytes > 0 || logoBytes > 0;
            const overheadBytes = hasPayload ? (logoBytes > 0 ? 94 : 86) : 0;
            const totalBytes = hasPayload ? (textBytes + logoBytes + overheadBytes) : 0;

            const cfg = getVideoKarlsConfig();
            const totalBpp = cfg.BitsR.length + cfg.BitsG.length + cfg.BitsB.length;
            const w = videoEmbedState.videoWidth || vCanvas?.width || 0;
            const h = videoEmbedState.videoHeight || vCanvas?.height || 0;
            const framePixels = (w > 0 && h > 0) ? (w * h) : 0;

            const roiMode = document.querySelector('input[name="video-embed-roi-mode"]:checked')?.value || 'full';
            let roiPixels = framePixels;
            if (roiMode === 'manual') {
                const rw = Math.max(0, videoEmbedState.roi.w || 0);
                const rh = Math.max(0, videoEmbedState.roi.h || 0);
                roiPixels = rw > 0 && rh > 0 ? Math.min(framePixels, rw * rh) : 0;
            } else if (roiMode === 'ai') {
                const pct = typeof videoEmbedState.detectedAiCoveragePct === 'number'
                    ? videoEmbedState.detectedAiCoveragePct
                    : 35;
                roiPixels = Math.floor(framePixels * (pct / 100));
            } else if (roiMode === 'grayscale') {
                const pct = typeof videoEmbedState.detectedCannyCoveragePct === 'number'
                    ? videoEmbedState.detectedCannyCoveragePct
                    : 15;
                roiPixels = Math.floor(framePixels * (pct / 100));
            }

            // Approximate KARLS skip ratio (~80% active pixels) + border beacon overhead
            const estimatedSingleFrameCap = roiPixels > 0
                ? Math.max(0, Math.floor((roiPixels * 0.78 * totalBpp) / 8) - 12)
                : 0;
            const frameInterval = getSelectedFrameInterval();
            const injectedFrames = videoEmbedState.videoTotalFrames > 0
                ? Math.max(1, Math.ceil(videoEmbedState.videoTotalFrames / frameInterval))
                : 1;
            const estimatedTotalVideoCap = estimatedSingleFrameCap * injectedFrames;
            const estCovPct = framePixels > 0 ? (roiPixels / framePixels) * 100 : 100;

            return {
                textBytes, logoBytes, overheadBytes, totalBytes,
                cfg, framePixels, roiMode, roiPixels,
                estimatedSingleFrameCap, frameInterval, injectedFrames,
                estimatedTotalVideoCap, estCovPct
            };
        }

        function renderVideoBudgetInstantPreview() {
            const est = computeVideoBudgetEstimate();
            renderBudgetNumbers(
                est.totalBytes,
                est.textBytes,
                est.logoBytes,
                est.overheadBytes,
                est.estimatedSingleFrameCap,
                est.estimatedTotalVideoCap,
                est.roiPixels,
                est.framePixels,
                { roiCoveragePercent: est.estCovPct, usedIntervalScan: false }
            );
        }

        function updateVideoCapacityBudget(debounceMsOverride = null) {
            const est = computeVideoBudgetEstimate();
            const {
                textBytes, logoBytes, overheadBytes, totalBytes,
                cfg, framePixels, roiMode, roiPixels,
                estimatedSingleFrameCap, frameInterval, injectedFrames,
                estimatedTotalVideoCap, estCovPct
            } = est;

            const roiX = videoEmbedState.roi.x || 0;
            const roiY = videoEmbedState.roi.y || 0;
            const roiW = videoEmbedState.roi.w || 0;
            const roiH = videoEmbedState.roi.h || 0;
            const cfgJson = JSON.stringify(cfg);
            const pwdVal = pwdInput?.value || '';
            const capSig = [
                videoEmbedState.videoSessionId || videoEmbedState.videoFile?.name || '',
                frameInterval,
                roiMode,
                roiMode === 'manual' ? `${roiX}_${roiY}_${roiW}_${roiH}` : 'auto',
                cfgJson,
                pwdVal
            ].join('|');

            // If capacity parameters didn't change (only text or logo changed), reuse cached scan metrics immediately
            if (videoEmbedState.videoFile && videoEmbedState.lastCapacitySignature === capSig) {
                const covPct = videoEmbedState.roiCoveragePercent ?? 100;
                renderBudgetNumbers(
                    totalBytes,
                    textBytes,
                    logoBytes,
                    overheadBytes,
                    videoEmbedState.singleFrameCapacity,
                    videoEmbedState.totalVideoCapacity,
                    Math.round(framePixels * (covPct / 100)),
                    framePixels,
                    {
                        minFrameIndex: videoEmbedState.minFrameIndex,
                        maxFrameCapacity: videoEmbedState.maxFrameCapacity,
                        maxFrameIndex: videoEmbedState.maxFrameIndex,
                        validEmbeddedFrames: videoEmbedState.validEmbeddedFrames,
                        skippedEmptyFrames: videoEmbedState.skippedEmptyFrames,
                        usedIntervalScan: videoEmbedState.usedIntervalScan,
                        roiCoveragePercent: covPct
                    }
                );
                return;
            }

            // Always render instant client-side ROI capacity immediately so UI never stays at 0 Bytes while scanning
            renderBudgetNumbers(
                totalBytes, textBytes, logoBytes, overheadBytes,
                estimatedSingleFrameCap, estimatedTotalVideoCap,
                roiPixels, framePixels,
                { roiCoveragePercent: estCovPct, usedIntervalScan: false }
            );

            if (!videoEmbedState.videoFile) {
                return;
            }

            // Abort any superseded in-flight backend scan so CPU isn't wasted on stale intervals
            if (videoCapAbortController) {
                videoCapAbortController.abort();
                videoCapAbortController = null;
            }

            const reqSeq = ++videoCapRequestSeq;
            const s3Badge = document.getElementById('video-karls-matrix-budget-badge');
            const s3ScanNote = document.getElementById('video-karls-interval-scan-note');
            if (s3Badge) {
                s3Badge.className = 'badge badge-secondary';
                s3Badge.textContent = `⏳ Scanning (Every ${frameInterval}f)...`;
            }
            if (s3ScanNote) {
                s3ScanNote.style.display = 'block';
                s3ScanNote.textContent = `⏳ Scanning sampled frames (interval=${frameInterval}) for exact minimum capacity...`;
            }

            const delayMs = typeof debounceMsOverride === 'number' ? debounceMsOverride : 220;
            clearTimeout(videoCapDebounceTimer);
            videoCapDebounceTimer = setTimeout(async () => {
                videoCapAbortController = new AbortController();
                try {
                    const fd = new FormData();
                    if (videoEmbedState.videoSessionId) {
                        fd.append('videoSessionId', videoEmbedState.videoSessionId);
                    } else if (videoEmbedState.referenceFrameFile) {
                        fd.append('frameImage', videoEmbedState.referenceFrameFile);
                    }
                    fd.append('width', videoEmbedState.videoWidth || vCanvas?.width || 640);
                    fd.append('height', videoEmbedState.videoHeight || vCanvas?.height || 480);
                    fd.append('totalFrames', videoEmbedState.videoTotalFrames || 0);
                    fd.append('frameInterval', frameInterval);
                    fd.append('roiMode', roiMode);
                    fd.append('roiX', roiX);
                    fd.append('roiY', roiY);
                    fd.append('roiWidth', roiW);
                    fd.append('roiHeight', roiH);
                    fd.append('configJson', cfgJson);
                    fd.append('password', pwdVal);

                    const res = await fetch('/api/videoid/video-embed-capacity', {
                        method: 'POST',
                        body: fd,
                        signal: videoCapAbortController.signal
                    });
                    if (reqSeq !== videoCapRequestSeq) return;
                    const rawText = await res.text();
                    const data = rawText ? (() => { try { return JSON.parse(rawText); } catch { return null; } })() : null;
                    if (reqSeq !== videoCapRequestSeq) return;

                    if (res.ok && data && data.success) {
                        const singleCap = data.singleFrameCapacityBytes ?? data.frameCapacityBytes ?? estimatedSingleFrameCap;
                        const totCap = data.totalVideoCapacityBytes ?? estimatedTotalVideoCap;
                        const covPct = data.roiCoveragePercent ?? 100;
                        videoEmbedState.singleFrameCapacity = singleCap;
                        videoEmbedState.totalVideoCapacity = totCap;
                        videoEmbedState.roiCoveragePercent = covPct;
                        videoEmbedState.minFrameIndex = data.minFrameIndex ?? 0;
                        videoEmbedState.maxFrameCapacity = data.maxFrameCapacityBytes ?? singleCap;
                        videoEmbedState.maxFrameIndex = data.maxFrameIndex ?? 0;
                        videoEmbedState.validEmbeddedFrames = data.validEmbeddedFrames ?? injectedFrames;
                        videoEmbedState.skippedEmptyFrames = data.skippedEmptyFrames ?? 0;
                        videoEmbedState.usedIntervalScan = !!data.usedIntervalScan;
                        videoEmbedState.lastCapacitySignature = capSig;

                        // Re-read latest text/logo sizes in case user edited text while scan ran
                        const curText = messageInput?.value || '';
                        const curTextBytes = curText ? new TextEncoder().encode(curText).length : 0;
                        const curLogoBytes = videoEmbedState.logoFile ? videoEmbedState.logoFile.size : 0;
                        const curHasPayload = curTextBytes > 0 || curLogoBytes > 0;
                        const curOverhead = curHasPayload ? (curLogoBytes > 0 ? 94 : 86) : 0;
                        const curTotalBytes = curHasPayload ? (curTextBytes + curLogoBytes + curOverhead) : 0;

                        renderBudgetNumbers(
                            curTotalBytes,
                            curTextBytes,
                            curLogoBytes,
                            curOverhead,
                            singleCap,
                            totCap,
                            Math.round(framePixels * (covPct / 100)),
                            framePixels,
                            {
                                minFrameIndex: videoEmbedState.minFrameIndex,
                                maxFrameCapacity: videoEmbedState.maxFrameCapacity,
                                maxFrameIndex: videoEmbedState.maxFrameIndex,
                                validEmbeddedFrames: videoEmbedState.validEmbeddedFrames,
                                skippedEmptyFrames: videoEmbedState.skippedEmptyFrames,
                                usedIntervalScan: videoEmbedState.usedIntervalScan,
                                roiCoveragePercent: covPct
                            }
                        );
                    } else {
                        // Do not leave badge stuck at "Scanning..." if backend returned error or non-JSON
                        renderVideoBudgetInstantPreview();
                        if (s3ScanNote) {
                            s3ScanNote.style.display = 'block';
                            s3ScanNote.textContent = `ℹ️ Showing live ROI estimate (${data?.errorMessage || `HTTP ${res.status}`}).`;
                        }
                    }
                } catch (err) {
                    if (err?.name !== 'AbortError') {
                        console.warn('Video capacity check failed:', err);
                        renderVideoBudgetInstantPreview();
                    }
                }
            }, delayMs);
        }

        function renderBudgetNumbers(totalBytes, textBytes, logoBytes, overheadBytes, frameCap, totalCap, roiPixels, framePixels, scanInfo = null) {
            const textElem = document.getElementById('video-budget-text-size');
            const logoElem = document.getElementById('video-budget-logo-size');
            const overheadElem = document.getElementById('video-budget-overhead-size');
            const totalElem = document.getElementById('video-budget-total-size');
            const frameCapElem = document.getElementById('video-budget-frame-capacity');
            const totalCapElem = document.getElementById('video-budget-total-capacity');
            const statusBadge = document.getElementById('video-budget-status-badge');
            const progressFill = document.getElementById('video-budget-progress-fill');
            const meterUsedText = document.getElementById('video-budget-meter-used-text');
            const meterPercentText = document.getElementById('video-budget-meter-percent-text');
            const meterMaxText = document.getElementById('video-budget-meter-max-text');
            const alertBox = document.getElementById('video-budget-alert-box');
            const alertMsg = document.getElementById('video-budget-alert-msg');

            const s3Fill = document.getElementById('video-karls-matrix-progress-fill');
            const s3Used = document.getElementById('video-karls-matrix-used-text');
            const s3Percent = document.getElementById('video-karls-matrix-percent-text');
            const s3Max = document.getElementById('video-karls-matrix-max-text');
            const s3Badge = document.getElementById('video-karls-matrix-budget-badge');
            const s3Coverage = document.getElementById('video-karls-matrix-coverage-text');
            const s3Cap = document.getElementById('video-karls-matrix-cap-text');
            const s3Req = document.getElementById('video-karls-matrix-req-text');
            const s3Alert = document.getElementById('video-karls-matrix-budget-alert');
            const s3ScanNote = document.getElementById('video-karls-interval-scan-note');

            const statCoverage = document.getElementById('video-stat-roi-coverage');
            const statFrameCap = document.getElementById('video-stat-frame-capacity');
            const statTotalCap = document.getElementById('video-stat-total-capacity');
            const statTotalPayload = document.getElementById('video-stat-total-payload');

            const coveragePct = (scanInfo && typeof scanInfo.roiCoveragePercent === 'number')
                ? scanInfo.roiCoveragePercent.toFixed(1)
                : (framePixels > 0 ? ((roiPixels / framePixels) * 100).toFixed(1) : '100');

            const minFrameSuffix = (scanInfo && scanInfo.usedIntervalScan) ? ` (F${scanInfo.minFrameIndex})` : '';

            if (textElem) textElem.innerHTML = `${(textBytes / 1024).toFixed(2)} KB <small class="text-dim">(${textBytes} B)</small>`;
            if (logoElem) logoElem.innerHTML = logoBytes > 0 ? `${(logoBytes / 1024).toFixed(2)} KB <small class="text-dim">(${logoBytes} B)</small>` : `0.00 KB <small class="text-dim">(No Logo)</small>`;
            if (overheadElem) overheadElem.innerHTML = `${(overheadBytes / 1024).toFixed(2)} KB <small class="text-dim">(${overheadBytes} B: AES-GCM+HMAC)</small>`;
            if (totalElem) totalElem.innerHTML = `<strong>${(totalBytes / 1024).toFixed(2)} KB</strong> <small class="text-dim">(${totalBytes} B)</small>`;
            if (frameCapElem) frameCapElem.textContent = `${(frameCap / 1024).toFixed(2)} KB (${formatBytes(frameCap)})${minFrameSuffix}`;
            if (totalCapElem) totalCapElem.textContent = `${(totalCap / 1024).toFixed(2)} KB (${formatBytes(totalCap)})`;

            if (statCoverage) statCoverage.textContent = `${coveragePct}%${minFrameSuffix}`;
            if (statFrameCap) statFrameCap.textContent = `${formatBytes(frameCap)}${minFrameSuffix}`;
            if (statTotalCap) statTotalCap.textContent = formatBytes(totalCap);
            if (statTotalPayload) statTotalPayload.textContent = `${(totalBytes / 1024).toFixed(2)} KB`;

            if (s3Coverage) s3Coverage.textContent = `${coveragePct}%${minFrameSuffix}`;
            if (s3Cap) s3Cap.textContent = `${(frameCap / 1024).toFixed(2)} KB${minFrameSuffix}`;
            if (s3Req) s3Req.textContent = `${(totalBytes / 1024).toFixed(2)} KB`;

            if (s3ScanNote) {
                if (scanInfo && scanInfo.usedIntervalScan) {
                    const skipText = scanInfo.skippedEmptyFrames > 0 ? ` • ${scanInfo.skippedEmptyFrames} empty skipped` : '';
                    s3ScanNote.style.display = 'block';
                    s3ScanNote.textContent = `⏱️ Interval Scan: Bottleneck Frame ${scanInfo.minFrameIndex} (${formatBytes(frameCap)}) • Peak Frame ${scanInfo.maxFrameIndex} (${formatBytes(scanInfo.maxFrameCapacity)}) • ${scanInfo.validEmbeddedFrames} valid frames${skipText}`;
                } else {
                    s3ScanNote.style.display = 'none';
                }
            }

            const percent = frameCap > 0 ? Math.min(100, (totalBytes / frameCap) * 100) : (totalBytes > 0 ? 100 : 0);
            const isOver = totalBytes > frameCap && (frameCap > 0 || (!!videoEmbedState.videoFile && !!videoEmbedState.usedIntervalScan));

            let fillBg = 'var(--accent-green)';
            let badgeClass = 'badge-success';
            let badgeText = '🟢 Optimal';

            if (totalBytes === 0) {
                badgeClass = 'badge-secondary';
                badgeText = '⚪ Ready';
            } else if (isOver) {
                fillBg = '#ef4444';
                badgeClass = 'badge-danger';
                badgeText = '🔴 Over Capacity';
            } else if (percent > 85) {
                fillBg = '#f59e0b';
                badgeClass = 'badge-warning';
                badgeText = `⚡ Nearing Limit (${percent.toFixed(1)}%)`;
            }

            if (progressFill) {
                progressFill.style.width = `${percent}%`;
                progressFill.style.background = fillBg;
            }
            if (meterUsedText) meterUsedText.textContent = `Payload: ${(totalBytes / 1024).toFixed(2)} KB`;
            if (meterPercentText) meterPercentText.textContent = `${percent.toFixed(1)}% of Frame ROI`;
            if (meterMaxText) meterMaxText.textContent = `Frame Max: ${(frameCap / 1024).toFixed(2)} KB`;

            if (s3Fill) {
                s3Fill.style.width = `${percent}%`;
                s3Fill.style.background = fillBg;
            }
            if (s3Used) s3Used.textContent = `Payload: ${(totalBytes / 1024).toFixed(2)} KB`;
            if (s3Percent) s3Percent.textContent = `${percent.toFixed(1)}% of Frame ROI`;
            if (s3Max) s3Max.textContent = `Max: ${(frameCap / 1024).toFixed(2)} KB`;

            if (statusBadge) {
                statusBadge.className = `budget-badge badge ${badgeClass}`;
                statusBadge.textContent = badgeText;
            }
            if (s3Badge) {
                s3Badge.className = `badge ${badgeClass}`;
                s3Badge.textContent = badgeText;
            }

            if (isOver) {
                const excess = totalBytes - frameCap;
                const msg = `Insufficient single-frame capacity! Requires ${totalBytes} bytes, frame available: ${frameCap} bytes (${excess} bytes excess). Please expand the ROI area or enable more bits/channels.`;
                if (alertBox) {
                    alertBox.style.display = 'flex';
                    if (alertMsg) alertMsg.textContent = msg;
                }
                if (s3Alert) s3Alert.style.display = 'flex';
            } else {
                if (alertBox) alertBox.style.display = 'none';
                if (s3Alert) s3Alert.style.display = 'none';
            }
        }

        // Execute Embed Button
        btnExecuteEmbed?.addEventListener('click', async () => {
            if (!videoEmbedState.videoFile) {
                showToast('Please upload a carrier video first!', 'error');
                return;
            }
            const message = messageInput?.value.trim() || '';
            if (!message && !videoEmbedState.logoFile) {
                showToast('Please enter a secret message or attach a logo watermark!', 'error');
                return;
            }

            const roiMode = document.querySelector('input[name="video-embed-roi-mode"]:checked')?.value || 'full';
            const frameInterval = getSelectedFrameInterval();
            const outputFormat = document.querySelector('input[name="video-output-format"]:checked')?.value || 'mp4';
            const preserveAudio = document.getElementById('video-preserve-audio')?.checked !== false;
            const password = pwdInput?.value || '';
            const karlsConfigJson = JSON.stringify(getVideoKarlsConfig());

            const buildEmbedFormData = (includeVideoBlob) => {
                const fd = new FormData();
                if (includeVideoBlob) {
                    fd.append('videoFile', videoEmbedState.videoFile);
                }
                if (videoEmbedState.videoFile?.name) {
                    fd.append('originalFileName', videoEmbedState.videoFile.name);
                }
                fd.append('password', password);
                fd.append('message', message);
                fd.append('secretMessage', message);
                fd.append('roiMode', roiMode);
                fd.append('roiX', videoEmbedState.roi.x || 0);
                fd.append('roiY', videoEmbedState.roi.y || 0);
                fd.append('roiWidth', videoEmbedState.roi.w || 0);
                fd.append('roiHeight', videoEmbedState.roi.h || 0);
                fd.append('roiW', videoEmbedState.roi.w || 0);
                fd.append('roiH', videoEmbedState.roi.h || 0);
                if (videoEmbedState.logoFile) {
                    fd.append('logoFile', videoEmbedState.logoFile);
                    fd.append('logoImage', videoEmbedState.logoFile);
                }
                fd.append('configJson', karlsConfigJson);
                fd.append('karlsConfig', karlsConfigJson);
                fd.append('frameInterval', frameInterval);
                fd.append('outputFormat', outputFormat);
                fd.append('preserveAudio', preserveAudio ? 'true' : 'false');
                if (videoEmbedState.videoSessionId) {
                    fd.append('videoSessionId', videoEmbedState.videoSessionId);
                }
                return fd;
            };

            btnExecuteEmbed.disabled = true;
            btnExecuteEmbed.innerHTML = '<span class="spinner-border spinner-border-sm" role="status" aria-hidden="true"></span> ⏳ Embedding Secret Video Stream...';

            try {
                const parseJsonSafe = async (response) => {
                    const txt = await response.text();
                    if (!txt) return null;
                    try { return JSON.parse(txt); } catch { return null; }
                };

                const useSessionOnly = !!videoEmbedState.videoSessionId;
                let res = await fetch('/api/videoid/embed-secret-video', {
                    method: 'POST',
                    body: buildEmbedFormData(!useSessionOnly)
                });
                let data = await parseJsonSafe(res);

                // Auto-retry once with full videoFile upload if server-side session expired or older backend requires videoFile
                if (useSessionOnly && (!res.ok || !data || (!data.success && /session expired|no carrier video|videoFile/i.test(data.errorMessage || JSON.stringify(data.errors || ''))))) {
                    res = await fetch('/api/videoid/embed-secret-video', {
                        method: 'POST',
                        body: buildEmbedFormData(true)
                    });
                    data = await parseJsonSafe(res);
                }

                if (!data) {
                    throw new Error(`Server returned HTTP ${res.status} (${res.statusText || 'empty response'}).`);
                }
                if (!res.ok || !data.success) {
                    const validationMsg = data.errors ? Object.values(data.errors).flat().join(' ') : '';
                    throw new Error(data.errorMessage || data.message || validationMsg || data.title || 'Video embedding failed.');
                }

                const dlUrl = data.stegoVideoUrl || data.downloadUrl;
                let resultBlob = null;
                if (data.videoBase64 && data.videoBase64.startsWith('data:')) {
                    resultBlob = dataUrlToBlob(data.videoBase64);
                }
                if (!resultBlob && dlUrl) {
                    const dlRes = await fetch(dlUrl);
                    if (dlRes.ok) {
                        resultBlob = await dlRes.blob();
                    }
                }

                if (!resultBlob) {
                    throw new Error('Could not retrieve generated stego video stream.');
                }

                const outFileName = data.fileName || data.filename || 'stego_video.avi';
                const isAvi = outFileName.toLowerCase().endsWith('.avi');
                const videoMime = isAvi ? 'video/avi' : 'video/mp4';

                videoEmbedState.lastResultBlob = resultBlob;
                videoEmbedState.lastResultUrl = dlUrl;
                videoEmbedState.lastResultFilename = outFileName;
                videoEmbedState.lastKarlsConfigJson = karlsConfigJson;

                const successCard = document.getElementById('video-embed-success-card');
                if (successCard) successCard.style.display = 'block';

                document.getElementById('video-result-filename').textContent = outFileName;
                document.getElementById('video-result-injected').textContent = `${data.embeddedFrames || data.injectedFrames || 0} frames`;
                document.getElementById('video-result-filesize').textContent = formatBytes(resultBlob.size);
                document.getElementById('video-result-psnr').textContent = (data.avgPsnr || data.psnr) ? `${(data.avgPsnr || data.psnr).toFixed(2)} dB` : 'High Fidelity';
                const audioEl = document.getElementById('video-result-audio');
                if (audioEl) {
                    if (data.audioPreserved) {
                        audioEl.textContent = `🔊 Preserved (${data.audioCodecInfo || 'Lossless Remux'})`;
                        audioEl.style.color = 'var(--accent-green)';
                    } else if (data.sourceHasAudio) {
                        audioEl.textContent = `🔇 ${data.audioCodecInfo || 'Silent fallback'}`;
                        audioEl.style.color = 'var(--text-secondary)';
                    } else {
                        audioEl.textContent = `🔇 ${data.audioCodecInfo || 'No source audio'}`;
                        audioEl.style.color = 'var(--text-secondary)';
                    }
                }

                const resultPlayer = document.getElementById('video-result-player');
                if (resultPlayer) {
                    const previewSrc = data.webPreviewUrl || (isAvi ? null : URL.createObjectURL(resultBlob));
                    if (previewSrc) {
                        resultPlayer.src = previewSrc;
                        resultPlayer.load();
                    }
                }

                showToast('🎉 Video steganography successfully completed!', 'success');
                successCard?.scrollIntoView({ behavior: 'smooth' });
            } catch (err) {
                showToast(`Embedding failed: ${err.message}`, 'error');
            } finally {
                btnExecuteEmbed.disabled = false;
                btnExecuteEmbed.innerHTML = '<svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.5"><polygon points="23 7 16 12 23 17 23 7"/><rect x="1" y="5" width="15" height="14" rx="2" ry="2"/></svg> ⚡ Embed Secret & Generate Stego Video';
            }
        });

        // Download result button
        document.getElementById('btn-download-video-stego')?.addEventListener('click', () => {
            if (videoEmbedState.lastResultBlob) {
                triggerDownload(videoEmbedState.lastResultBlob, videoEmbedState.lastResultFilename || 'stego_video.avi');
            }
        });

        // Redirect to Extract Secret (Video)
        document.getElementById('btn-video-send-to-extractor')?.addEventListener('click', () => {
            if (!videoEmbedState.lastResultBlob) {
                showToast('No stego video available. Please embed a secret first.', 'error');
                return;
            }
            const outName = videoEmbedState.lastResultFilename || 'stego_video.avi';
            const isAvi = outName.toLowerCase().endsWith('.avi');
            const mimeType = isAvi ? 'video/avi' : 'video/mp4';
            const file = new File([videoEmbedState.lastResultBlob], outName, { type: mimeType });

            // Set into vextract tab
            setVideoExtractFile(file);
            setVideoExtractConfig(videoEmbedState.lastKarlsConfigJson);
            const pwd = pwdInput?.value || '';
            const extPwd = document.getElementById('vextract-password');
            if (extPwd && pwd) extPwd.value = pwd;

            switchVideoTab('vtab-extract-video');
            showToast('Loaded Stego Video & Password into Extract Secret (Video)! Ready to decrypt.', 'success');
        });

        // Redirect to Visual Quality Comparator
        document.getElementById('btn-video-send-to-comparator')?.addEventListener('click', () => {
            if (!videoEmbedState.videoFile || !videoEmbedState.lastResultBlob) {
                showToast('Original and Stego videos are required for comparison.', 'error');
                return;
            }
            const outName = videoEmbedState.lastResultFilename || 'stego_video.avi';
            const isAvi = outName.toLowerCase().endsWith('.avi');
            const mimeType = isAvi ? 'video/avi' : 'video/mp4';
            state.vcompareOrigFile = videoEmbedState.videoFile;
            state.vcompareStegoFile = new File([videoEmbedState.lastResultBlob], outName, { type: mimeType });
            const origLabel = document.getElementById('vcompare-orig-filename');
            const stegoLabel = document.getElementById('vcompare-stego-filename');
            if (origLabel) origLabel.textContent = state.vcompareOrigFile.name;
            if (stegoLabel) stegoLabel.textContent = state.vcompareStegoFile.name;
            switchVideoTab('vtab-compare');
            showToast('Loaded Original & Stego Video into Visual Quality Comparator!', 'success');
            setTimeout(() => {
                document.getElementById('btn-run-vcompare')?.click();
            }, 300);
        });

        // Initial setup with Full Matrix preset
        applyVideoKarlsPreset('full');
    }

    let setVideoExtractFile = () => { };
    let setVideoExtractConfig = () => { };

    function initVideoExtractSecretTab() {
        const vextractState = {
            videoFile: null,
            videoBlobUrl: null,
            extractedLogoBlob: null,
            karlsConfigJson: null
        };

        const dropzone = document.getElementById('vextract-dropzone');
        const fileInput = document.getElementById('vextract-file-input');
        const fileInfo = document.getElementById('vextract-file-info');
        const filenameLabel = document.getElementById('vextract-filename');
        const filesizeLabel = document.getElementById('vextract-filesize');
        const previewPlayer = document.getElementById('vextract-preview-player');
        const playerWrap = document.getElementById('vextract-player-wrap');
        const placeholder = document.getElementById('vextract-placeholder');
        const pwdInput = document.getElementById('vextract-password');
        const btnTogglePwd = document.getElementById('btn-toggle-vextract-pwd');
        const btnExtract = document.getElementById('btn-execute-video-extract');
        const resultBox = document.getElementById('vextract-result-box');
        const resultMsg = document.getElementById('vextract-result-message');
        const statusBadge = document.getElementById('vextract-status-badge');
        const integrityCard = document.getElementById('vextract-integrity-card');
        const frameBadge = document.getElementById('vextract-frame-badge');
        const logoWrap = document.getElementById('vextract-logo-wrap');
        const logoImg = document.getElementById('vextract-result-logo-img');
        const logoFormat = document.getElementById('vextract-logo-format');
        const btnDownloadLogo = document.getElementById('btn-download-vextract-logo');
        const btnCopyMsg = document.getElementById('btn-copy-vextract-msg');
        const manualRoiInputs = document.getElementById('vextract-manual-roi-inputs');
        const metaRoiType = document.getElementById('vextract-meta-roi-type');
        const metaFrame = document.getElementById('vextract-meta-frame');
        const metaCoords = document.getElementById('vextract-meta-coords');
        const metaMatrix = document.getElementById('vextract-meta-matrix');

        async function loadVideoFile(file) {
            if (!file) return;
            vextractState.videoFile = file;
            if (filenameLabel) filenameLabel.textContent = file.name;
            if (filesizeLabel) filesizeLabel.textContent = (file.size / (1024 * 1024)).toFixed(2) + ' MB';
            if (fileInfo) fileInfo.style.display = 'flex';

            if (vextractState.videoBlobUrl) URL.revokeObjectURL(vextractState.videoBlobUrl);
            vextractState.videoBlobUrl = URL.createObjectURL(file);

            const isAvi = file.name.toLowerCase().endsWith('.avi');
            if (previewPlayer) {
                if (!isAvi) {
                    previewPlayer.src = vextractState.videoBlobUrl;
                    previewPlayer.load();
                }
                if (playerWrap) playerWrap.style.display = 'block';
            }
            if (placeholder) placeholder.style.display = 'none';

            // If it's an AVI file, request a web-compatible H.264 MP4 preview stream from server
            if (isAvi) {
                try {
                    const fd = new FormData();
                    fd.append('videoFile', file);
                    const pRes = await fetch('/api/videoid/generate-web-preview', {
                        method: 'POST',
                        body: fd
                    });
                    if (pRes.ok) {
                        const pData = await pRes.json();
                        if (pData.success && pData.webPreviewUrl && previewPlayer) {
                            previewPlayer.src = pData.webPreviewUrl;
                            previewPlayer.load();
                        }
                    }
                } catch (e) {
                    console.warn('Could not generate web preview for AVI:', e);
                }
            }
        }

        setVideoExtractFile = loadVideoFile;
        setVideoExtractConfig = (cfgJson) => {
            vextractState.karlsConfigJson = cfgJson;
            if (cfgJson) {
                try {
                    const parsed = JSON.parse(cfgJson);
                    setVextractKarlsMatrixConfig(parsed);
                } catch { }
            }
        };

        function getVextractKarlsMatrixConfig() {
            const bitsR = [];
            const bitsG = [];
            const bitsB = [];
            if (document.getElementById('vext-karls-master-r')?.checked) {
                if (document.getElementById('vext-karls-r-0')?.checked) bitsR.push(0);
                if (document.getElementById('vext-karls-r-1')?.checked) bitsR.push(1);
                if (document.getElementById('vext-karls-r-2')?.checked) bitsR.push(2);
            }
            if (document.getElementById('vext-karls-master-g')?.checked) {
                if (document.getElementById('vext-karls-g-0')?.checked) bitsG.push(0);
                if (document.getElementById('vext-karls-g-1')?.checked) bitsG.push(1);
                if (document.getElementById('vext-karls-g-2')?.checked) bitsG.push(2);
            }
            if (document.getElementById('vext-karls-master-b')?.checked) {
                if (document.getElementById('vext-karls-b-0')?.checked) bitsB.push(0);
                if (document.getElementById('vext-karls-b-1')?.checked) bitsB.push(1);
                if (document.getElementById('vext-karls-b-2')?.checked) bitsB.push(2);
            }
            return {
                BitsR: bitsR,
                BitsG: bitsG,
                BitsB: bitsB
            };
        }

        function setVextractKarlsMatrixConfig(cfg) {
            if (!cfg) return;
            const r = cfg.BitsR || [];
            const g = cfg.BitsG || [];
            const b = cfg.BitsB || [];

            const mr = document.getElementById('vext-karls-master-r'); if (mr) mr.checked = r.length > 0;
            const r0 = document.getElementById('vext-karls-r-0'); if (r0) r0.checked = r.includes(0);
            const r1 = document.getElementById('vext-karls-r-1'); if (r1) r1.checked = r.includes(1);
            const r2 = document.getElementById('vext-karls-r-2'); if (r2) r2.checked = r.includes(2);

            const mg = document.getElementById('vext-karls-master-g'); if (mg) mg.checked = g.length > 0;
            const g0 = document.getElementById('vext-karls-g-0'); if (g0) g0.checked = g.includes(0);
            const g1 = document.getElementById('vext-karls-g-1'); if (g1) g1.checked = g.includes(1);
            const g2 = document.getElementById('vext-karls-g-2'); if (g2) g2.checked = g.includes(2);

            const mb = document.getElementById('vext-karls-master-b'); if (mb) mb.checked = b.length > 0;
            const b0 = document.getElementById('vext-karls-b-0'); if (b0) b0.checked = b.includes(0);
            const b1 = document.getElementById('vext-karls-b-1'); if (b1) b1.checked = b.includes(1);
            const b2 = document.getElementById('vext-karls-b-2'); if (b2) b2.checked = b.includes(2);

            updateVextractKarlsStats();
        }

        function updateVextractKarlsStats() {
            const cfg = getVextractKarlsMatrixConfig();
            const rDepth = cfg.BitsR.length;
            const gDepth = cfg.BitsG.length;
            const bDepth = cfg.BitsB.length;
            const totalBpp = rDepth + gDepth + bDepth;

            const dr = document.getElementById('vext-karls-depth-r'); if (dr) dr.textContent = `${rDepth} bpp`;
            const dg = document.getElementById('vext-karls-depth-g'); if (dg) dg.textContent = `${gDepth} bpp`;
            const db = document.getElementById('vext-karls-depth-b'); if (db) db.textContent = `${bDepth} bpp`;
            const badge = document.getElementById('vextract-karls-bpp-badge');
            const vextManualToggle = document.getElementById('vext-manual-matrix-toggle');
            if (badge) {
                if (vextManualToggle && !vextManualToggle.checked) {
                    badge.textContent = '⚡ Auto-Detect';
                } else {
                    badge.textContent = `${totalBpp} bpp (${totalBpp === 9 ? 'Default' : 'Custom'})`;
                }
            }
        }

        document.getElementById('vext-manual-matrix-toggle')?.addEventListener('change', (e) => {
            const panel = document.getElementById('vext-manual-matrix-panel');
            if (panel) panel.style.display = e.target.checked ? 'block' : 'none';
            updateVextractKarlsStats();
        });

        function applyVextractKarlsPreset(presetName) {
            document.querySelectorAll('.vext-karls-preset-btn').forEach(btn => {
                btn.classList.toggle('active', btn.dataset.preset === presetName);
            });
            if (presetName === 'full') {
                setVextractKarlsMatrixConfig({ BitsR: [0, 1, 2], BitsG: [0, 1, 2], BitsB: [0, 1, 2] });
            } else if (presetName === 'green-immune') {
                setVextractKarlsMatrixConfig({ BitsR: [0, 1, 2], BitsG: [], BitsB: [0, 1, 2] });
            } else if (presetName === 'stealth') {
                setVextractKarlsMatrixConfig({ BitsR: [0], BitsG: [0], BitsB: [0] });
            } else if (presetName === 'blue') {
                setVextractKarlsMatrixConfig({ BitsR: [], BitsG: [], BitsB: [0, 1, 2] });
            }
        }

        document.querySelectorAll('.vext-karls-preset-btn').forEach(btn => {
            btn.addEventListener('click', () => applyVextractKarlsPreset(btn.dataset.preset));
        });

        document.querySelectorAll('.vext-karls-master-chk, .vext-karls-bit-chk').forEach(chk => {
            chk.addEventListener('change', updateVextractKarlsStats);
        });

        // Initialize with Full Matrix preset
        applyVextractKarlsPreset('full');

        dropzone?.addEventListener('click', () => fileInput?.click());
        fileInput?.addEventListener('change', (e) => {
            if (e.target.files && e.target.files[0]) {
                loadVideoFile(e.target.files[0]);
            }
        });

        dropzone?.addEventListener('dragover', (e) => {
            e.preventDefault();
            dropzone.classList.add('dragover');
        });
        dropzone?.addEventListener('dragleave', () => dropzone.classList.remove('dragover'));
        dropzone?.addEventListener('drop', (e) => {
            e.preventDefault();
            dropzone.classList.remove('dragover');
            if (e.dataTransfer.files && e.dataTransfer.files[0]) {
                loadVideoFile(e.dataTransfer.files[0]);
            }
        });

        btnTogglePwd?.addEventListener('click', () => {
            if (pwdInput) pwdInput.type = pwdInput.type === 'password' ? 'text' : 'password';
        });

        document.querySelectorAll('input[name="vextract-roi-mode"]').forEach(radio => {
            radio.addEventListener('change', () => {
                if (manualRoiInputs) {
                    manualRoiInputs.style.display = radio.value === 'manual' ? 'block' : 'none';
                }
            });
        });

        btnCopyMsg?.addEventListener('click', () => {
            if (!resultMsg || !resultMsg.value) return;
            navigator.clipboard.writeText(resultMsg.value).then(() => {
                showToast('Confidential message copied to clipboard!', 'success');
            }).catch(() => {
                resultMsg.select();
                document.execCommand('copy');
                showToast('Copied to clipboard!', 'success');
            });
        });

        btnDownloadLogo?.addEventListener('click', () => {
            if (!vextractState.extractedLogoBlob) return;
            const url = URL.createObjectURL(vextractState.extractedLogoBlob);
            const a = document.createElement('a');
            a.href = url;
            a.download = 'extracted_secret_watermark.png';
            document.body.appendChild(a);
            a.click();
            document.body.removeChild(a);
            setTimeout(() => URL.revokeObjectURL(url), 1000);
        });

        btnExtract?.addEventListener('click', async () => {
            if (!vextractState.videoFile) {
                showToast('Please upload a stego video to extract.', 'error');
                return;
            }
            const pwd = pwdInput?.value?.trim() || '';
            if (!pwd) {
                showToast('Please enter the decryption password.', 'error');
                pwdInput?.focus();
                return;
            }

            const roiMode = document.querySelector('input[name="vextract-roi-mode"]:checked')?.value || 'auto';
            const rx = parseInt(document.getElementById('vextract-roi-x')?.value || '0', 10);
            const ry = parseInt(document.getElementById('vextract-roi-y')?.value || '0', 10);
            const rw = parseInt(document.getElementById('vextract-roi-w')?.value || '0', 10);
            const rh = parseInt(document.getElementById('vextract-roi-h')?.value || '0', 10);

            btnExtract.disabled = true;
            btnExtract.innerHTML = '<span class="spinner"></span> Decrypting Video Frames & Verifying HMAC...';
            if (statusBadge) {
                statusBadge.textContent = 'Decrypting...';
                statusBadge.className = 'badge badge-warning';
            }

            const controller = new AbortController();
            const timeoutId = setTimeout(() => controller.abort(), 180000);

            try {
                const fd = new FormData();
                fd.append('videoFile', vextractState.videoFile);
                fd.append('video', vextractState.videoFile);
                fd.append('password', pwd);
                fd.append('roiMode', roiMode);
                fd.append('roiX', rx);
                fd.append('roiY', ry);
                fd.append('roiWidth', rw);
                fd.append('roiHeight', rh);
                const useManualVextMatrix = document.getElementById('vext-manual-matrix-toggle')?.checked === true;
                const karlsCfg = useManualVextMatrix ? JSON.stringify(getVextractKarlsMatrixConfig()) : 'auto';
                fd.append('configJson', karlsCfg);

                const res = await fetch('/api/videoid/extract-secret-video', {
                    method: 'POST',
                    body: fd,
                    signal: controller.signal
                });

                if (!res.ok) {
                    throw new Error(`HTTP ${res.status}: ${res.statusText}`);
                }

                const data = await res.json();
                if (!data.success) {
                    throw new Error(data.errorMessage || 'Extraction failed. Incorrect password, invalid ROI, or video does not contain a valid secret payload.');
                }

                if (placeholder) placeholder.style.display = 'none';
                if (resultBox) resultBox.style.display = 'block';

                if (statusBadge) {
                    statusBadge.textContent = '✅ Decrypted & Verified';
                    statusBadge.className = 'badge badge-success';
                }

                if (resultMsg) resultMsg.value = data.message || '(Empty message)';
                if (frameBadge) frameBadge.textContent = `Frame ${data.detectedFrameIndex ?? 0}`;

                if (metaRoiType) metaRoiType.textContent = (data.detectedRoi && data.detectedRoi.type) ? data.detectedRoi.type : 'Auto Beacon';
                if (metaFrame) metaFrame.textContent = `Frame ${data.detectedFrameIndex ?? 0}`;
                if (metaCoords) {
                    if (data.detectedRoi) {
                        metaCoords.textContent = `[${data.detectedRoi.x}, ${data.detectedRoi.y}, ${data.detectedRoi.width}×${data.detectedRoi.height}]`;
                    } else {
                        metaCoords.textContent = 'Global / Beacon';
                    }
                }
                if (metaMatrix) {
                    metaMatrix.textContent = data.detectedMatrix || 'Auto-Detected';
                }

                if (data.hasLogo && data.logoBase64) {
                    if (logoWrap) logoWrap.style.display = 'block';
                    if (logoImg) logoImg.src = data.logoBase64;
                    try {
                        const bRes = await fetch(data.logoBase64);
                        vextractState.extractedLogoBlob = await bRes.blob();
                    } catch { }
                } else {
                    if (logoWrap) logoWrap.style.display = 'none';
                }

                if (data.webPreviewUrl && previewPlayer) {
                    previewPlayer.src = data.webPreviewUrl;
                    previewPlayer.load();
                }

                showToast('🎉 Video secret payload extracted and authenticated successfully!', 'success');
            } catch (err) {
                console.error('Video extraction error:', err);
                if (statusBadge) {
                    statusBadge.textContent = '❌ Decryption Failed';
                    statusBadge.className = 'badge badge-danger';
                }
                const errorText = err.name === 'AbortError'
                    ? 'Decryption timed out. Please check your video file and encryption key.'
                    : (err.message || 'Video secret extraction failed.');
                showToast(errorText, 'error');
            } finally {
                clearTimeout(timeoutId);
                btnExtract.disabled = false;
                btnExtract.innerHTML = `
                    <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.5">
                        <rect x="3" y="11" width="18" height="11" rx="2" ry="2" />
                        <path d="M7 11V7a5 5 0 0 1 10 0v4" />
                    </svg>
                    🔓 Decrypt & Extract Video Secret
                `;
            }
        });
    }

    // Initialize Video Embed Secret Tab
    initVideoEmbedSecretTab();
    // Initialize Video Extract Secret Tab
    initVideoExtractSecretTab();
});
