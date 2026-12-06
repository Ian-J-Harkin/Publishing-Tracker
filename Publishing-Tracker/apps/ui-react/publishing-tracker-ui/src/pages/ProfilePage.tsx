import React, { useState, useEffect } from 'react';
import { User } from '../types/user';
import { LinkedProvider, SsoProvider } from '../types/auth';
import { useDependencies } from '../context/DependencyContext';
import { getApiErrorMessage } from '../utils/apiError';

const LINK_ERROR_MESSAGES: Record<string, string> = {
    linked_elsewhere: 'That account is already linked to a different user.',
    sso_failed: 'Linking failed. Please try again.',
};

const ProfilePage: React.FC = () => {
    const { users, auth } = useDependencies();
    const [profile, setProfile] = useState<User | null>(null);
    const [firstName, setFirstName] = useState('');
    const [lastName, setLastName] = useState('');
    const [oldPassword, setOldPassword] = useState('');
    const [newPassword, setNewPassword] = useState('');
    const [confirmPassword, setConfirmPassword] = useState('');
    const [newSsoPassword, setNewSsoPassword] = useState('');
    const [confirmSsoPassword, setConfirmSsoPassword] = useState('');

    const [profileMessage, setProfileMessage] = useState({ text: '', type: '' });
    const [passwordMessage, setPasswordMessage] = useState({ text: '', type: '' });
    const [newAccountPasswordMessage, setNewAccountPasswordMessage] = useState({ text: '', type: '' });
    const [isLoading, setIsLoading] = useState(true);

    const [availableProviders, setAvailableProviders] = useState<SsoProvider[]>([]);
    const [linkedProviders, setLinkedProviders] = useState<LinkedProvider[]>([]);
    const [hasPassword, setHasPassword] = useState(true);
    const [linkingMessage, setLinkingMessage] = useState({ text: '', type: '' });

    useEffect(() => {
        loadProfile();
        loadLinkedProviders();
        auth.getSsoProviders().then(setAvailableProviders).catch(() => setAvailableProviders([]));
        handleLinkReturn();
    }, []);

    const handleLinkReturn = () => {
        const params = new URLSearchParams(window.location.search);
        const linked = params.get('linked');
        const linkError = params.get('linkError');
        if (!linked && !linkError) return;

        window.history.replaceState(null, '', window.location.pathname);
        if (linked) {
            setLinkingMessage({ text: `Linked ${linked} to your account.`, type: 'success' });
        } else if (linkError) {
            setLinkingMessage({ text: LINK_ERROR_MESSAGES[linkError] ?? 'Linking failed. Please try again.', type: 'error' });
        }
    };

    const loadProfile = async () => {
        try {
            const data = await users.getProfile();
            setProfile(data);
            setFirstName(data.firstName);
            setLastName(data.lastName);
        } catch (error) {
            console.error("Failed to load profile", error);
        } finally {
            setIsLoading(false);
        }
    };

    const loadLinkedProviders = async () => {
        try {
            const data = await auth.getLinkedProviders();
            setLinkedProviders(data.providers);
            setHasPassword(data.hasPassword);
        } catch (error) {
            console.error("Failed to load linked providers", error);
        }
    };

    const handleLinkProvider = async (providerName: string) => {
        setLinkingMessage({ text: '', type: '' });
        try {
            const code = await auth.getLinkIntentCode();
            window.location.href = auth.getSsoLinkUrl(providerName, code);
        } catch (error) {
            setLinkingMessage({ text: getApiErrorMessage(error, 'Failed to start linking'), type: 'error' });
        }
    };

    const handleUnlinkProvider = async (id: number) => {
        setLinkingMessage({ text: '', type: '' });
        try {
            await auth.unlinkProvider(id);
            setLinkingMessage({ text: 'Provider unlinked.', type: 'success' });
            await loadLinkedProviders();
        } catch (error) {
            setLinkingMessage({ text: getApiErrorMessage(error, 'Failed to unlink provider'), type: 'error' });
        }
    };

    const handleSetPassword = async (e: React.FormEvent) => {
        e.preventDefault();
        setNewAccountPasswordMessage({ text: '', type: '' });

        if (newSsoPassword !== confirmSsoPassword) {
            setNewAccountPasswordMessage({ text: 'Passwords do not match', type: 'error' });
            return;
        }

        try {
            await users.setPassword(newSsoPassword);
            setNewAccountPasswordMessage({ text: 'Password set successfully!', type: 'success' });
            setNewSsoPassword('');
            setConfirmSsoPassword('');
            setHasPassword(true);
        } catch (error) {
            setNewAccountPasswordMessage({ text: getApiErrorMessage(error, 'Failed to set password'), type: 'error' });
        }
    };

    const linkedProviderNames = new Set(linkedProviders.map(p => p.provider));
    const unlinkedProviders = availableProviders.filter(p => !linkedProviderNames.has(p.name));
    const canUnlink = (providerId: number) =>
        hasPassword || linkedProviders.filter(p => p.id !== providerId).length > 0;

    const handleUpdateProfile = async (e: React.FormEvent) => {
        e.preventDefault();
        setProfileMessage({ text: '', type: '' });
        try {
            await users.updateProfile(firstName, lastName);
            setProfileMessage({ text: 'Profile updated successfully!', type: 'success' });
            if (profile) {
                setProfile({ ...profile, firstName, lastName });
            }
        } catch (error) {
            setProfileMessage({ text: getApiErrorMessage(error, 'Failed to update profile'), type: 'error' });
        }
    };

    const handleChangePassword = async (e: React.FormEvent) => {
        e.preventDefault();
        setPasswordMessage({ text: '', type: '' });

        if (newPassword !== confirmPassword) {
            setPasswordMessage({ text: 'New passwords do not match', type: 'error' });
            return;
        }

        try {
            await users.changePassword(oldPassword, newPassword);
            setPasswordMessage({ text: 'Password changed successfully!', type: 'success' });
            setOldPassword('');
            setNewPassword('');
            setConfirmPassword('');
        } catch (error) {
            setPasswordMessage({ text: getApiErrorMessage(error, 'Failed to change password'), type: 'error' });
        }
    };

    if (isLoading) {
        return <div className="loading-spinner">Loading Profile...</div>;
    }

    return (
        <div className="page-container">
            <h1 className="page-title">My Profile</h1>
            <p className="page-subtitle">Manage your personal information and security settings.</p>

            <div className="form-card" style={{ marginBottom: '2rem' }}>
                <h2>Profile Information</h2>
                <p><strong>Email:</strong> {profile?.email}</p>
                <p><strong>Role:</strong> {profile?.role}</p>

                {profileMessage.text && (
                    <div className={`alert alert-${profileMessage.type}`}>
                        {profileMessage.text}
                    </div>
                )}

                <form onSubmit={handleUpdateProfile} style={{ marginTop: '1rem' }}>
                    <div className="form-group">
                        <label>First Name</label>
                        <input
                            type="text"
                            value={firstName}
                            onChange={(e) => setFirstName(e.target.value)}
                            required
                        />
                    </div>
                    <div className="form-group">
                        <label>Last Name</label>
                        <input
                            type="text"
                            value={lastName}
                            onChange={(e) => setLastName(e.target.value)}
                            required
                        />
                    </div>
                    <button type="submit" className="btn btn-primary">Update Profile</button>
                </form>
            </div>

            {hasPassword ? (
                <div className="form-card" style={{ marginBottom: '2rem' }}>
                    <h2>Change Password</h2>
                    {passwordMessage.text && (
                        <div className={`alert alert-${passwordMessage.type}`}>
                            {passwordMessage.text}
                        </div>
                    )}
                    <form onSubmit={handleChangePassword} style={{ marginTop: '1rem' }}>
                        <div className="form-group">
                            <label>Current Password</label>
                            <input
                                type="password"
                                value={oldPassword}
                                onChange={(e) => setOldPassword(e.target.value)}
                                required
                            />
                        </div>
                        <div className="form-group">
                            <label>New Password</label>
                            <input
                                type="password"
                                value={newPassword}
                                onChange={(e) => setNewPassword(e.target.value)}
                                required
                            />
                        </div>
                        <div className="form-group">
                            <label>Confirm New Password</label>
                            <input
                                type="password"
                                value={confirmPassword}
                                onChange={(e) => setConfirmPassword(e.target.value)}
                                required
                            />
                        </div>
                        <button type="submit" className="btn btn-secondary">Change Password</button>
                    </form>
                </div>
            ) : (
                <div className="form-card" style={{ marginBottom: '2rem' }}>
                    <h2>Set a Password</h2>
                    <p>Your account currently signs in only through an external provider. Set a password so you can also sign in directly, or in case you need to unlink your last provider.</p>
                    {newAccountPasswordMessage.text && (
                        <div className={`alert alert-${newAccountPasswordMessage.type}`}>
                            {newAccountPasswordMessage.text}
                        </div>
                    )}
                    <form onSubmit={handleSetPassword} style={{ marginTop: '1rem' }}>
                        <div className="form-group">
                            <label>New Password</label>
                            <input
                                type="password"
                                value={newSsoPassword}
                                onChange={(e) => setNewSsoPassword(e.target.value)}
                                required
                            />
                        </div>
                        <div className="form-group">
                            <label>Confirm Password</label>
                            <input
                                type="password"
                                value={confirmSsoPassword}
                                onChange={(e) => setConfirmSsoPassword(e.target.value)}
                                required
                            />
                        </div>
                        <button type="submit" className="btn btn-secondary">Set Password</button>
                    </form>
                </div>
            )}

            <div className="form-card">
                <h2>Linked Sign-In Providers</h2>
                {linkingMessage.text && (
                    <div className={`alert alert-${linkingMessage.type}`} data-cy="linking-message">
                        {linkingMessage.text}
                    </div>
                )}

                {linkedProviders.length > 0 ? (
                    <ul style={{ marginTop: '1rem' }}>
                        {linkedProviders.map((provider) => (
                            <li key={provider.id} style={{ marginBottom: '0.5rem' }}>
                                <strong>{provider.provider}</strong>
                                {provider.emailAtLink ? ` (${provider.emailAtLink})` : ''}
                                {' '}
                                <button
                                    type="button"
                                    className="btn btn-secondary"
                                    disabled={!canUnlink(provider.id)}
                                    title={!canUnlink(provider.id) ? 'This is your only sign-in method. Set a password first.' : undefined}
                                    onClick={() => handleUnlinkProvider(provider.id)}
                                >
                                    Unlink
                                </button>
                            </li>
                        ))}
                    </ul>
                ) : (
                    <p style={{ marginTop: '1rem' }}>No providers linked yet.</p>
                )}

                {unlinkedProviders.length > 0 && (
                    <div style={{ marginTop: '1rem' }}>
                        {unlinkedProviders.map((provider) => (
                            <button
                                key={provider.name}
                                type="button"
                                className="btn btn-primary"
                                style={{ marginRight: '0.5rem' }}
                                onClick={() => handleLinkProvider(provider.name)}
                            >
                                Link {provider.displayName}
                            </button>
                        ))}
                    </div>
                )}
            </div>
        </div>
    );
};

export default ProfilePage;
